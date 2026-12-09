using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using LLama;
using LLama.Common;
using LLama.Native;
using LLama.Sampling;
using Notchify.Core;
using Notchify.Core.Ai;
using Notchify.Core.Diagnostics;

namespace Notchify.App.Ai;

public enum AiState
{
    NotDownloaded,
    /// <summary>Model on disk, not loaded in memory (loads in a few seconds on demand).</summary>
    Idle,
    Downloading,
    Verifying,
    Loading,
    Ready,
    Failed,
}

/// <summary>Download progress: bytes so far / total.</summary>
public readonly record struct DownloadProgress(long Received, long Total)
{
    public double Fraction => Total <= 0 ? 0 : Math.Clamp((double)Received / Total, 0, 1);
}

/// <summary>
/// A free AI that runs entirely on this PC (llama.cpp through LLamaSharp). No account, key or
/// internet needed after a one-time model download, which starts automatically the first
/// time the AI tab is opened. Uses the GPU through Vulkan (AMD, NVIDIA, Intel) and falls back
/// to the CPU. The model is unloaded after a few idle minutes to give the memory back.
/// </summary>
public sealed class LocalAiService : IDisposable
{
    private static readonly TimeSpan UnloadAfter = TimeSpan.FromMinutes(4);
    private static int _nativeConfigured;

    private readonly LocalModelInfo _model = LocalModelInfo.Default;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _prepareLock = new();
    private readonly System.Threading.Timer _idleTimer;
    private LLamaWeights? _weights;
    private ModelParams? _params;
    private Task? _preparing;
    private bool _disposed;

    public LocalAiService()
    {
        _idleTimer = new System.Threading.Timer(_ => Unload(), null, Timeout.Infinite, Timeout.Infinite);
        State = File.Exists(ModelPath) ? AiState.Idle : AiState.NotDownloaded;
    }

    /// <summary>Raised from any thread when <see cref="State"/> or progress changes.</summary>
    public event EventHandler? StateChanged;

    public AiState State { get; private set; }
    public DownloadProgress Progress { get; private set; }
    public string? Error { get; private set; }
    public bool UsingGpu { get; private set; }
    public LocalModelInfo Model => _model;
    public string ModelPath => Path.Combine(AppPaths.ModelsDirectory, _model.FileName);
    public bool IsModelOnDisk => File.Exists(ModelPath);

    /// <summary>Downloads (if needed) and loads the model. Safe to call repeatedly.</summary>
    public Task PrepareAsync()
    {
        lock (_prepareLock)
        {
            if (_preparing is { IsCompleted: false }) return _preparing;
            if (State == AiState.Ready && _weights is not null) return Task.CompletedTask;
            _preparing = Task.Run(PrepareCoreAsync);
            return _preparing;
        }
    }

    private async Task PrepareCoreAsync()
    {
        try
        {
            Error = null;
            if (!IsModelOnDisk) await DownloadAsync();
            await LoadAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Local AI preparation failed.", ex);
            Error = ex switch
            {
                HttpRequestException or IOException when !IsModelOnDisk => "Não foi possível baixar a IA. Verifique a internet e tente de novo.",
                _ => "Não foi possível iniciar a IA neste computador.",
            };
            SetState(AiState.Failed);
        }
    }

    // ───────────────────────────── download ─────────────────────────────

    private async Task DownloadAsync()
    {
        var part = ModelPath + ".part";
        SetState(AiState.Downloading);
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Notchify/1.0 (Windows desktop app)");

        // Resume a partial download (Hugging Face supports HTTP ranges).
        long existing = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (existing > _model.SizeBytes) { File.Delete(part); existing = 0; }

        using var request = new HttpRequestMessage(HttpMethod.Get, _model.Url);
        if (existing > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(existing, null);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        if (existing > 0 && response.StatusCode != System.Net.HttpStatusCode.PartialContent) existing = 0; // server ignored the range
        response.EnsureSuccessStatusCode();

        await using (var source = await response.Content.ReadAsStreamAsync())
        await using (var target = new FileStream(part, existing > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, useAsync: true))
        {
            var buffer = new byte[1 << 20];
            var received = existing;
            var lastReport = 0L;
            int read;
            while ((read = await source.ReadAsync(buffer)) > 0)
            {
                if (_disposed) return;
                await target.WriteAsync(buffer.AsMemory(0, read));
                received += read;
                if (received - lastReport > 4 << 20 || received == _model.SizeBytes)
                {
                    lastReport = received;
                    Progress = new DownloadProgress(received, _model.SizeBytes);
                    StateChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        SetState(AiState.Verifying);
        string hash;
        await using (var check = File.OpenRead(part)) hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(check));
        if (!hash.Equals(_model.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(part);
            throw new IOException("Downloaded model failed the integrity check.");
        }
        File.Move(part, ModelPath, overwrite: true);
        Log.Info("Local AI model downloaded and verified.");
    }

    // ───────────────────────────── load / unload ─────────────────────────────

    private async Task LoadAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_weights is not null) { SetState(AiState.Ready); return; }
            SetState(AiState.Loading);
            ConfigureNative();
            var p = new ModelParams(ModelPath) { ContextSize = 4096, GpuLayerCount = 99 };
            try
            {
                _weights = await LLamaWeights.LoadFromFileAsync(p);
                UsingGpu = NativeApi.llama_supports_gpu_offload();
            }
            catch (Exception ex)
            {
                // GPU out of memory or driver trouble: same model on the CPU.
                Log.Warn("Loading on the GPU failed; retrying on the CPU.", ex);
                p = new ModelParams(ModelPath) { ContextSize = 4096, GpuLayerCount = 0 };
                _weights = await LLamaWeights.LoadFromFileAsync(p);
                UsingGpu = false;
            }
            _params = p;
            Log.Info($"Local AI ready ({(UsingGpu ? "GPU/Vulkan" : "CPU")}).");
            SetState(AiState.Ready);
            ArmIdleTimer();
        }
        finally
        {
            _gate.Release();
        }
    }

    private static void ConfigureNative()
    {
        if (Interlocked.Exchange(ref _nativeConfigured, 1) == 1) return;
        try
        {
            // Look next to Notchify.exe, not in the current directory (which is System32 when
            // Windows starts the app at sign-in).
            NativeLibraryConfig.All
                .WithSearchDirectory(AppContext.BaseDirectory)
                .WithVulkan(true)
                .WithAutoFallback(true)
                .WithLogCallback((level, message) =>
                {
                    // Only real errors; "Continue" lines (progress dots) sort above Error in the enum.
                    if (level == LLamaLogLevel.Error && message.Trim().Trim('.').Length > 0) Log.Warn("llama: " + message.TrimEnd());
                });
        }
        catch (Exception ex)
        {
            // Already loaded by an earlier call: the existing configuration stays.
            Log.Warn("llama native configuration skipped.", ex);
        }
    }

    private void ArmIdleTimer() => _idleTimer.Change(UnloadAfter, Timeout.InfiniteTimeSpan);

    /// <summary>Frees the model's memory (it reloads in a few seconds on the next question).</summary>
    public void Unload()
    {
        if (!_gate.Wait(0)) { ArmIdleTimer(); return; } // busy answering: try again later
        try
        {
            if (_weights is null) return;
            _weights.Dispose();
            _weights = null;
            _params = null;
            Log.Info("Local AI unloaded after being idle.");
            SetState(AiState.Idle);
        }
        finally
        {
            _gate.Release();
        }
    }

    // ───────────────────────────── answering ─────────────────────────────

    /// <summary>Streams the answer piece by piece. Call <see cref="PrepareAsync"/> first.</summary>
    public async IAsyncEnumerable<string> AskAsync(IReadOnlyList<ChatTurn> history, string question,
        [EnumeratorCancellation] CancellationToken ct)
    {
        await PrepareAsync();
        if (State != AiState.Ready) yield break;

        await _gate.WaitAsync(ct);
        try
        {
            _idleTimer.Change(Timeout.Infinite, Timeout.Infinite);
            if (_weights is null || _params is null) yield break;
            var executor = new StatelessExecutor(_weights, _params);
            var inference = new InferenceParams
            {
                MaxTokens = 700,
                AntiPrompts = new[] { LocalChat.EndOfTurn },
                SamplingPipeline = new DefaultSamplingPipeline { Temperature = 0.45f, TopP = 0.9f, RepeatPenalty = 1.05f },
            };
            var prompt = LocalChat.BuildPrompt(history, question);
            await foreach (var piece in executor.InferAsync(prompt, inference, ct).ConfigureAwait(false))
                yield return piece;
        }
        finally
        {
            _gate.Release();
            ArmIdleTimer();
        }
    }

    private void SetState(AiState state)
    {
        State = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _idleTimer.Dispose();
        _weights?.Dispose();
        _weights = null;
    }
}

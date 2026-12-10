using System.IO;
using System.Threading.Channels;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Notchify.Core;
using Notchify.Core.Ai;
using Notchify.Core.Diagnostics;
using SherpaOnnx;

namespace Notchify.App.Ai;

public enum VoiceState
{
    Off,
    Preparing,     // downloading / loading the voice models
    Listening,     // waiting for "Silex"
    Awake,         // heard "Silex", waiting for the question
    Thinking,      // the AI is answering
    Speaking,      // reading the answer aloud
    Failed,
}

/// <summary>
/// Hands-free assistant: listens for the wake word ("Silex"), transcribes the question,
/// asks the local AI and reads the answer aloud with a neural voice. Everything runs on
/// this PC (Silero VAD + keyword spotter + Parakeet + Piper through sherpa-onnx); the only network use is the
/// one-time model download. The microphone is processed in memory and never recorded.
/// </summary>
public sealed class VoiceAssistant : IDisposable
{
    private const int SampleRate = 16000;
    private const int VadWindow = 512;                 // Silero VAD frame at 16 kHz
    private static readonly TimeSpan AwakeWindow = TimeSpan.FromSeconds(7);

    private readonly Func<string, CancellationToken, Task<string>> _answer;
    private readonly Channel<float[]> _audio = Channel.CreateBounded<float[]>(new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest });
    private readonly object _sync = new();
    private CancellationTokenSource? _cts;
    private Task? _worker;
    private WaveInEvent? _mic;
    private VoiceActivityDetector? _vad;
    private KeywordSpotter? _kws;
    private OnlineStream? _kwsStream;
    private DateTime _kwsHitAt = DateTime.MinValue;
    private OfflineRecognizer? _asr;
    private OfflineTts? _tts;
    private string _voice = VoiceModels.DefaultVoice;
    private DateTime _awakeUntil;
    private volatile bool _muted;     // true while speaking, so it never hears itself
    private IWavePlayer? _player;

    /// <param name="answer">Asks the AI (shows the exchange in the UI) and returns the answer text.</param>
    public VoiceAssistant(Func<string, CancellationToken, Task<string>> answer)
    {
        _answer = answer;
    }

    /// <summary>Raised (any thread) on state changes.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Test hook: every transcription (never written to disk or logs).</summary>
    public event EventHandler<string>? Transcribed;

    /// <summary>Raised (any thread) when the wake word was heard; the UI can react.</summary>
    public event EventHandler? WakeHeard;

    public VoiceState State { get; private set; } = VoiceState.Off;

    /// <summary>Loudness (0..1) of the speech playing right now; drives the mascot's "talking".</summary>
    public double OutputLevel => _outputLevel;
    private volatile float _outputLevel;
    public string? Error { get; private set; }
    public double DownloadFraction { get; private set; }

    /// <summary>Temporarily ignore the microphone (e.g. while a fullscreen game is running).</summary>
    public bool Paused { get; set; }

    public string Voice
    {
        get => _voice;
        set
        {
            if (!VoiceModels.Voices.ContainsKey(value) || value == _voice) return;
            _voice = value;
            lock (_sync)
            {
                _tts?.Dispose();
                _tts = null; // reloaded on next use
            }
        }
    }

    public bool IsRunning => _worker is { IsCompleted: false };

    /// <summary>Test hook: receives audio that would be played (samples, rate) instead of the speakers.</summary>
    public Func<float[], int, CancellationToken, Task>? PlaybackOverride { get; set; }

    /// <summary>Test hook: feeds 16 kHz mono audio as if it came from the microphone.</summary>
    public void InjectAudio(float[] samples16k) => _audio.Writer.TryWrite(samples16k);

    private bool _useMicrophone = true;

    public void Start(bool useMicrophone = true)
    {
        if (IsRunning) return;
        _useMicrophone = useMicrophone;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _worker = Task.Run(() => RunAsync(ct), ct);
    }

    /// <summary>Push-to-talk: skip the wake word and listen for a question right away.</summary>
    public void ListenNow()
    {
        if (State is not (VoiceState.Listening or VoiceState.Awake)) return;
        _awakeUntil = DateTime.UtcNow + AwakeWindow;
        SetState(VoiceState.Awake);
        _ = PlayAsync(Chime(), CancellationToken.None);
    }

    public void Stop()
    {
        _cts?.Cancel();
        StopMic();
        StopPlayback();
        SetState(VoiceState.Off);
    }

    // ───────────────────────────── main loop ─────────────────────────────

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            SetState(VoiceState.Preparing);
            var dir = await VoiceModels.EnsureAsync(_voice, p =>
            {
                if (p - DownloadFraction < 0.01 && p < 1) return; // at most ~100 updates
                DownloadFraction = p;
                StateChanged?.Invoke(this, EventArgs.Empty);
            }, ct);
            LoadRecognition(dir);
            if (_useMicrophone) StartMic();
            Log.Info($"Voice assistant listening (microphone: {(_useMicrophone ? WaveInEvent.GetCapabilities(0).ProductName : "test input")}).");
            SetState(VoiceState.Listening);

            var frame = new List<float>(VadWindow * 4);
            await foreach (var chunk in _audio.Reader.ReadAllAsync(ct))
            {
                if (_muted || Paused) { frame.Clear(); continue; }
                SpotKeyword(chunk);
                frame.AddRange(chunk);
                var offset = 0;
                while (frame.Count - offset >= VadWindow)
                {
                    _vad!.AcceptWaveform(frame.GetRange(offset, VadWindow).ToArray());
                    offset += VadWindow;
                }
                frame.RemoveRange(0, offset);

                if (_vad!.IsSpeechDetected())
                {
                    _lastSpeechAt = DateTime.UtcNow;
                    PreloadRecognizer(); // loads while the person is still talking
                }
                else
                {
                    ReleaseIdleModels();
                }

                while (!_vad!.IsEmpty())
                {
                    var samples = _vad.Front().Samples;
                    _vad.Pop();
                    await HandleUtteranceAsync(samples, ct);
                }

                if (State == VoiceState.Awake && DateTime.UtcNow > _awakeUntil) SetState(VoiceState.Listening);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            Log.Error("Voice assistant stopped.", ex);
            Error = ex is IOException or System.Net.Http.HttpRequestException
                ? "Não foi possível baixar os arquivos de voz. Verifique a internet."
                : "O microfone ou a voz não puderam ser iniciados.";
            SetState(VoiceState.Failed);
        }
        finally
        {
            StopMic();
        }
    }

    private async Task HandleUtteranceAsync(float[] samples, CancellationToken ct)
    {
        if (samples.Length < SampleRate * 0.35) return;       // clicks and coughs
        if (samples.Length > SampleRate * 20) return;         // long monologues are never commands

        // Did the keyword spotter hear "Silex" during this utterance?
        var spotted = DateTime.UtcNow - _kwsHitAt < TimeSpan.FromSeconds(samples.Length / (double)SampleRate + 1.5);
        if (spotted) _kwsHitAt = DateTime.MinValue;

        _lastSpeechAt = DateTime.UtcNow;
        var text = Transcribe(await EnsureRecognizerAsync(), samples);
        Transcribed?.Invoke(this, text);
        if (string.IsNullOrWhiteSpace(text) && !spotted) return;

        string question;
        if (State == VoiceState.Awake)
        {
            // Already woken: this utterance is the question (it may repeat the wake word).
            var again = WakeWord.Match(text);
            question = again.Matched ? again.Question : text.Trim();
            if (question.Length == 0) { _awakeUntil = DateTime.UtcNow + AwakeWindow; return; }
        }
        else
        {
            var match = WakeWord.Match(text);
            // The spotter is the main detector; the transcript is the backup and gives the question.
            if (!match.Matched && spotted) match = new WakeMatch(true, WakeWord.QuestionAfterGarbledWake(text));
            if (!match.Matched) return;
            Log.Info("Wake word heard.");
            WakeHeard?.Invoke(this, EventArgs.Empty);
            if (!match.HasQuestion)
            {
                _awakeUntil = DateTime.UtcNow + AwakeWindow;
                SetState(VoiceState.Awake);
                await PlayAsync(Chime(), ct);
                return;
            }
            question = match.Question;
        }

        SetState(VoiceState.Thinking);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Log.Info($"Voice: question received ({question.Length} chars).");
        string answer;
        try
        {
            // Never let one stuck answer stop the assistant from listening again.
            answer = await _answer(question, ct).WaitAsync(TimeSpan.FromSeconds(60), ct);
            Log.Info($"Voice: answer ready ({answer.Length} chars) in {sw.Elapsed.TotalSeconds:F1}s.");
        }
        catch (TimeoutException)
        {
            Log.Warn("Voice: the answer took too long; listening again.");
            answer = "Desculpe, demorei demais para responder.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error("Voice question failed.", ex);
            answer = "Desculpe, não consegui responder agora.";
        }

        if (!string.IsNullOrWhiteSpace(answer))
        {
            SetState(VoiceState.Speaking);
            await SpeakSafelyAsync(answer, ct);
        }
        SetState(VoiceState.Listening);
    }

    private void SpotKeyword(float[] chunk)
    {
        if (_kws is null || _kwsStream is null) return;
        _kwsStream.AcceptWaveform(SampleRate, chunk);
        while (_kws.IsReady(_kwsStream))
        {
            _kws.Decode(_kwsStream);
            if (string.IsNullOrEmpty(_kws.GetResult(_kwsStream).Keyword)) continue;
            _kws.Reset(_kwsStream);
            _kwsHitAt = DateTime.UtcNow;
        }
    }

    private static string Transcribe(OfflineRecognizer asr, float[] samples)
    {
        using var stream = asr.CreateStream();
        stream.AcceptWaveform(SampleRate, samples);
        asr.Decode(stream);
        return stream.Result.Text.Trim();
    }

    // ───────────────────────────── speaking ─────────────────────────────

    /// <summary>
    /// Reads an answer aloud from outside the listening loop (typed questions, the 🔊 button).
    /// The microphone is ignored meanwhile, so the assistant never hears itself.
    /// </summary>
    public async Task SayAsync(string text)
    {
        var listening = IsRunning && State is VoiceState.Listening or VoiceState.Awake;
        if (listening) SetState(VoiceState.Speaking);
        try
        {
            await SpeakSafelyAsync(text, CancellationToken.None);
        }
        finally
        {
            if (listening && State == VoiceState.Speaking) SetState(VoiceState.Listening);
        }
    }

    private async Task SpeakSafelyAsync(string text, CancellationToken ct)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await SpeakAsync(text, ct).WaitAsync(TimeSpan.FromSeconds(90), ct);
            _lastSpokeAt = DateTime.UtcNow;
            Log.Info($"Voice: spoke in {sw.Elapsed.TotalSeconds:F1}s.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.Error("Voice: could not speak the answer.", ex);
            StopPlayback();
            _muted = false;
        }
    }

    /// <summary>Reads text aloud with the selected neural voice.</summary>
    public async Task SpeakAsync(string text, CancellationToken ct = default)
    {
        var clean = SpeechText.ForSpeech(text);
        if (clean.Length == 0) return;
        var voice = _voice;
        if (!VoiceModels.IsReady(voice)) await VoiceModels.EnsureAsync(voice, _ => { }, ct); // a newly chosen voice
        OfflineTts tts;
        lock (_sync)
        {
            _tts ??= LoadTts(VoiceModels.VoiceDirectory(voice), voice);
            tts = _tts;
        }
        var audio = await Task.Run(() => tts.Generate(clean, 1.0f, 0), ct);
        await PlayAsync((audio.Samples, audio.SampleRate), ct);
    }

    private async Task PlayAsync((float[] Samples, int Rate) audio, CancellationToken ct)
    {
        if (audio.Samples.Length == 0) return;
        _muted = true;
        try
        {
            if (PlaybackOverride is not null)
            {
                await PlaybackOverride(audio.Samples, audio.Rate, ct);
                return;
            }
            var seconds = audio.Samples.Length / (double)audio.Rate;
            var played = await PlayOnceAsync(audio, ct);
            // A player that stops far too early has failed silently: try the classic one.
            if (played < seconds * 0.6 && !ct.IsCancellationRequested)
            {
                Log.Warn($"Voice: WASAPI played only {played:F1}s of {seconds:F1}s; retrying with WaveOut.");
                played = await PlayWithWaveOutAsync(audio, ct);
            }
            Log.Info($"Voice: played {played:F1}s of {seconds:F1}s.");
            await Task.Delay(350, CancellationToken.None); // let the room echo die down
        }
        finally
        {
            _vad?.Clear();
            _muted = false;
        }
    }

    /// <summary>
    /// Plays through WASAPI shared mode on the default output device (what Windows itself
    /// uses), converted to the device's own mix rate and channel count so no driver-side
    /// format conversion is needed. Returns how many seconds actually played.
    /// </summary>
    private async Task<double> PlayOnceAsync((float[] Samples, int Rate) audio, CancellationToken ct)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            var mix = device.AudioClient.MixFormat;
            var pcm = ConvertFor(audio.Samples, audio.Rate, mix.SampleRate, mix.Channels);
            var provider = new FloatSampleProvider(pcm, mix.SampleRate, mix.Channels, l => _outputLevel = l);
            using var player = new WasapiOut(device, AudioClientShareMode.Shared, true, 80);
            return await RunPlayerAsync(player, provider, audio.Samples.Length / (double)audio.Rate, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn("Voice: WASAPI playback failed.", ex);
            return 0;
        }
    }

    /// <summary>Fallback: classic WaveOut with 16-bit PCM (the most widely supported format).</summary>
    private async Task<double> PlayWithWaveOutAsync((float[] Samples, int Rate) audio, CancellationToken ct)
    {
        try
        {
            var provider = new FloatSampleProvider(audio.Samples, audio.Rate, 1, l => _outputLevel = l);
            using var player = new WaveOutEvent { DesiredLatency = 150 };
            return await RunPlayerAsync(player, new SampleToWaveProvider16(provider), audio.Samples.Length / (double)audio.Rate, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn("Voice: WaveOut playback failed.", ex);
            return 0;
        }
    }

    private async Task<double> RunPlayerAsync(IWavePlayer player, object source, double seconds, CancellationToken ct)
    {
        var done = new TaskCompletionSource();
        player.PlaybackStopped += (_, e) =>
        {
            if (e.Exception is not null) Log.Warn("Voice: the audio device stopped with an error.", e.Exception);
            done.TrySetResult();
        };
        switch (source)
        {
            case ISampleProvider sp: player.Init(sp); break;
            case IWaveProvider wp: player.Init(wp); break;
        }
        lock (_sync) { _player = player; }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        player.Play();
        using (ct.Register(() => player.Stop()))
        {
            if (await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(seconds + 5), CancellationToken.None)) != done.Task)
            {
                Log.Warn("Voice: playback did not report its end; stopping it.");
                _ = Task.Run(() => { try { player.Stop(); } catch { /* ignore */ } });
            }
        }
        lock (_sync) { if (ReferenceEquals(_player, player)) _player = null; }
        _outputLevel = 0;
        return sw.Elapsed.TotalSeconds;
    }

    /// <summary>Linear resampling to the device rate and copying mono to every channel.</summary>
    private static float[] ConvertFor(float[] mono, int fromRate, int toRate, int channels)
    {
        var ratio = (double)fromRate / toRate;
        var frames = (int)(mono.Length / ratio);
        var output = new float[frames * channels];
        for (var i = 0; i < frames; i++)
        {
            var pos = i * ratio;
            var j = (int)pos;
            var f = (float)(pos - j);
            var a = mono[Math.Min(j, mono.Length - 1)];
            var b = mono[Math.Min(j + 1, mono.Length - 1)];
            var v = a + (b - a) * f;
            for (var c = 0; c < channels; c++) output[i * channels + c] = v;
        }
        return output;
    }

    /// <summary>Two soft rising notes: "I'm listening".</summary>
    private static (float[] Samples, int Rate) Chime()
    {
        const int rate = 22050;
        var notes = new[] { (Freq: 880.0, Ms: 90), (Freq: 1318.5, Ms: 130) };
        var samples = new List<float>();
        foreach (var (freq, ms) in notes)
        {
            var n = rate * ms / 1000;
            for (var i = 0; i < n; i++)
            {
                var env = Math.Sin(Math.PI * i / n);           // smooth fade in/out
                samples.Add((float)(0.18 * env * Math.Sin(2 * Math.PI * freq * i / rate)));
            }
        }
        return (samples.ToArray(), rate);
    }

    private void StopPlayback()
    {
        lock (_sync)
        {
            try { _player?.Stop(); } catch { /* ignore */ }
        }
    }

    // ───────────────────────────── models & devices ─────────────────────────────

    private void LoadRecognition(string dir)
    {
        var vadConfig = new VadModelConfig();
        vadConfig.SileroVad.Model = Path.Combine(dir, VoiceModels.VadFile);
        vadConfig.SileroVad.Threshold = 0.5f;
        vadConfig.SileroVad.MinSilenceDuration = 0.6f;   // a short pause ends the sentence
        vadConfig.SileroVad.MinSpeechDuration = 0.25f;
        vadConfig.SileroVad.MaxSpeechDuration = 15f;
        vadConfig.SileroVad.WindowSize = VadWindow;
        vadConfig.SampleRate = SampleRate;
        vadConfig.NumThreads = 1;
        _vad = new VoiceActivityDetector(vadConfig, 30);

        var kwsDir = Path.Combine(dir, VoiceModels.KwsFolder);
        var keywords = Path.Combine(kwsDir, "silex-keywords.txt");
        File.WriteAllLines(keywords, VoiceModels.SilexKeywords);
        var kwsConfig = new KeywordSpotterConfig();
        kwsConfig.FeatConfig.SampleRate = SampleRate;
        kwsConfig.FeatConfig.FeatureDim = 80;
        kwsConfig.ModelConfig.Transducer.Encoder = Path.Combine(kwsDir, VoiceModels.KwsEncoder);
        kwsConfig.ModelConfig.Transducer.Decoder = Path.Combine(kwsDir, VoiceModels.KwsDecoder);
        kwsConfig.ModelConfig.Transducer.Joiner = Path.Combine(kwsDir, VoiceModels.KwsJoiner);
        kwsConfig.ModelConfig.Tokens = Path.Combine(kwsDir, VoiceModels.KwsTokens);
        kwsConfig.ModelConfig.NumThreads = 1;
        kwsConfig.ModelConfig.Provider = "cpu";
        kwsConfig.KeywordsScore = 2.0f;
        kwsConfig.KeywordsThreshold = 0.05f;   // tuned: no false alarms on ordinary Portuguese speech
        kwsConfig.KeywordsFile = keywords;
        _kws = new KeywordSpotter(kwsConfig);
        _kwsStream = _kws.CreateStream();

        _modelDir = dir; // the speech recogniser itself is loaded on demand (see EnsureRecognizer)
    }

    // ───────────────────────────── on-demand models (memory) ─────────────────────────────
    // The recogniser takes ~700 MB and the voice ~100 MB. They are loaded only when needed
    // and released after a quiet period, so an idle Notchify stays small.

    private static readonly TimeSpan RecognizerIdle = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan VoiceIdle = TimeSpan.FromSeconds(60);
    private string? _modelDir;
    private Task<OfflineRecognizer>? _asrLoading;
    private DateTime _lastSpeechAt = DateTime.MinValue;
    private DateTime _lastSpokeAt = DateTime.MinValue;

    /// <summary>Starts loading the recogniser in the background (as soon as someone starts talking).</summary>
    private void PreloadRecognizer()
    {
        if (_asr is not null || _asrLoading is not null || _modelDir is null) return;
        var dir = _modelDir;
        _asrLoading = Task.Run(() => CreateRecognizer(dir));
    }

    private async Task<OfflineRecognizer> EnsureRecognizerAsync()
    {
        if (_asr is not null) return _asr;
        PreloadRecognizer();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        _asr = await _asrLoading!;
        _asrLoading = null;
        Log.Info($"Voice: speech recogniser loaded (waited {sw.Elapsed.TotalSeconds:F1}s).");
        return _asr;
    }

    /// <summary>Frees models nobody has needed for a while (called from the listening loop).</summary>
    private void ReleaseIdleModels()
    {
        var now = DateTime.UtcNow;
        if (_asr is not null && _asrLoading is null && now - _lastSpeechAt > RecognizerIdle && State == VoiceState.Listening)
        {
            _asr.Dispose();
            _asr = null;
            Log.Info("Voice: speech recogniser released (quiet for a while).");
        }
        if (now - _lastSpokeAt > VoiceIdle && State is VoiceState.Listening or VoiceState.Awake)
        {
            lock (_sync)
            {
                if (_tts is null) return;
                _tts.Dispose();
                _tts = null;
            }
            Log.Info("Voice: neural voice released.");
        }
    }

    private static OfflineRecognizer CreateRecognizer(string dir)
    {
        var asrConfig = new OfflineRecognizerConfig();
        var asrDir = Path.Combine(dir, VoiceModels.AsrFolder);
        asrConfig.ModelConfig.Transducer.Encoder = Path.Combine(asrDir, VoiceModels.AsrEncoder);
        asrConfig.ModelConfig.Transducer.Decoder = Path.Combine(asrDir, VoiceModels.AsrDecoder);
        asrConfig.ModelConfig.Transducer.Joiner = Path.Combine(asrDir, VoiceModels.AsrJoiner);
        asrConfig.ModelConfig.ModelType = "nemo_transducer";
        asrConfig.DecodingMethod = "greedy_search";
        asrConfig.ModelConfig.Tokens = Path.Combine(asrDir, VoiceModels.AsrTokens);
        asrConfig.ModelConfig.NumThreads = Math.Clamp(Environment.ProcessorCount / 2, 2, 6);
        asrConfig.ModelConfig.Provider = "cpu";
        return new OfflineRecognizer(asrConfig);
    }

    private static OfflineTts LoadTts(string dir, string voice)
    {
        var cfg = new OfflineTtsConfig();
        cfg.Model.Vits.Model = Path.Combine(dir, $"pt_BR-{voice}.onnx");
        cfg.Model.Vits.Tokens = Path.Combine(dir, "tokens.txt");
        cfg.Model.Vits.DataDir = Path.Combine(dir, "espeak-ng-data");
        cfg.Model.NumThreads = 2;
        cfg.Model.Provider = "cpu";
        cfg.MaxNumSentences = 2;
        return new OfflineTts(cfg);
    }

    private void StartMic()
    {
        if (WaveInEvent.DeviceCount == 0) throw new InvalidOperationException("No microphone.");
        _mic = new WaveInEvent { WaveFormat = new WaveFormat(SampleRate, 16, 1), BufferMilliseconds = 100, DeviceNumber = -1 };
        _mic.DataAvailable += (_, e) =>
        {
            var count = e.BytesRecorded / 2;
            var samples = new float[count];
            for (var i = 0; i < count; i++) samples[i] = BitConverter.ToInt16(e.Buffer, i * 2) / 32768f;
            _audio.Writer.TryWrite(samples);
        };
        _mic.StartRecording();
    }

    private void StopMic()
    {
        var mic = Interlocked.Exchange(ref _mic, null);
        if (mic is null) return;
        try { mic.StopRecording(); } catch { /* device gone */ }
        mic.Dispose();
    }

    private void SetState(VoiceState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        Stop();
        _vad?.Dispose();
        _kwsStream?.Dispose();
        _kws?.Dispose();
        _asr?.Dispose();
        lock (_sync) { _tts?.Dispose(); _tts = null; }
    }

    /// <summary>Plays a float buffer through NAudio.</summary>
    private sealed class FloatSampleProvider : ISampleProvider
    {
        private readonly float[] _samples;
        private readonly Action<float>? _level;
        private int _position;

        public FloatSampleProvider(float[] samples, int rate, int channels, Action<float>? level = null)
        {
            _samples = samples;
            _level = level;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(rate, channels);
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            var n = Math.Min(count, _samples.Length - _position);
            if (n <= 0) return 0;
            // Element by element on purpose: NAudio may hand us a byte buffer viewed as float[]
            // (WaveBuffer), which Array.Copy rejects with ArrayTypeMismatchException.
            double sum = 0;
            for (var i = 0; i < n; i++)
            {
                var v = _samples[_position + i];
                buffer[offset + i] = v;
                sum += v * v;
            }
            _position += n;
            // Speech RMS is roughly 0.03 (soft) .. 0.25 (loud); map it to 0..1.
            _level?.Invoke((float)Math.Clamp(Math.Sqrt(sum / n) * 5, 0, 1));
            return n;
        }
    }
}

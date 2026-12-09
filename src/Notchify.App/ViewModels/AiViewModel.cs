using System.Collections.ObjectModel;
using System.Windows.Threading;
using Notchify.App.Ai;
using Notchify.App.Mvvm;
using Notchify.Core.Ai;
using Notchify.Core.Diagnostics;
using Notchify.Core.Formatting;

namespace Notchify.App.ViewModels;

/// <summary>One chat bubble. Assistant bubbles fill in while the answer streams.</summary>
public sealed class ChatBubble : ObservableObject
{
    private string _text;
    private bool _isStreaming;

    public ChatBubble(bool isUser, string text, bool streaming = false)
    {
        IsUser = isUser;
        _text = text;
        _isStreaming = streaming;
    }

    public bool IsUser { get; }
    public bool IsAssistant => !IsUser;

    public string Text
    {
        get => _text;
        set
        {
            if (Set(ref _text, value)) Raise(nameof(IsWaiting));
        }
    }

    public bool IsStreaming
    {
        get => _isStreaming;
        set
        {
            if (Set(ref _isStreaming, value)) Raise(nameof(IsWaiting));
        }
    }

    /// <summary>Streaming but nothing written yet: show the typing dots.</summary>
    public bool IsWaiting => _isStreaming && string.IsNullOrEmpty(_text);
}

/// <summary>The "IA" tab: a small chat with the local model.</summary>
public sealed class AiViewModel : ObservableObject
{
    private readonly LocalAiService _service;
    private readonly Dispatcher _dispatcher;
    private string _input = string.Empty;
    private CancellationTokenSource? _answerCts;
    private bool _isAnswering;

    public AiViewModel(LocalAiService service, Dispatcher dispatcher)
    {
        _service = service;
        _dispatcher = dispatcher;
        _service.StateChanged += (_, _) => _dispatcher.BeginInvoke(RaiseState);
        SendCommand = new RelayCommand(Send, () => CanSend);
        StopCommand = new RelayCommand(() => _answerCts?.Cancel(), () => _isAnswering);
        ClearCommand = new RelayCommand(Clear, () => Messages.Count > 0 && !_isAnswering);
        RetryCommand = new RelayCommand(() => _ = _service.PrepareAsync());
        AskSuggestionCommand = new RelayCommand(p =>
        {
            if (p is not string s) return;
            Input = s;
            Send();
        });
    }

    public ObservableCollection<ChatBubble> Messages { get; } = new();

    private VoiceAssistant? _voice;

    /// <summary>The voice assistant (set once at startup) for the microphone button.</summary>
    public VoiceAssistant? Voice
    {
        get => _voice;
        set
        {
            _voice = value;
            if (_voice is not null) _voice.StateChanged += (_, _) => _dispatcher.BeginInvoke(() =>
            {
                Raise(nameof(CanListen));
                Raise(nameof(IsHearing));
                Raise(nameof(VoiceOn));
                ListenCommand.RaiseCanExecuteChanged();
            });
        }
    }

    /// <summary>The voice assistant is on (shows the 🔊 button on answers).</summary>
    public bool VoiceOn => _voice is { IsRunning: true };

    /// <summary>🔊 on an answer: read it (again) aloud.</summary>
    public RelayCommand SpeakBubbleCommand => _speakBubbleCommand ??= new RelayCommand(p =>
    {
        if (p is ChatBubble { Text.Length: > 0 } bubble && _voice is not null) _ = _voice.SayAsync(bubble.Text);
    });
    private RelayCommand? _speakBubbleCommand;

    /// <summary>Voice is on and idle: the microphone button can be used.</summary>
    public bool CanListen => _voice is { State: VoiceState.Listening or VoiceState.Awake };

    /// <summary>Waiting for a spoken question right now (button highlighted).</summary>
    public bool IsHearing => _voice?.State == VoiceState.Awake;

    public RelayCommand ListenCommand => _listenCommand ??= new RelayCommand(() => _voice?.ListenNow(), () => CanListen);
    private RelayCommand? _listenCommand;

    public RelayCommand SendCommand { get; }
    public RelayCommand StopCommand { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand RetryCommand { get; }
    public RelayCommand AskSuggestionCommand { get; }

    /// <summary>Raised when a new bubble appears or text grows (the view scrolls to the end).</summary>
    public event EventHandler? ContentGrew;

    public string Input
    {
        get => _input;
        set
        {
            if (!Set(ref _input, value ?? string.Empty)) return;
            SendCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsAnswering
    {
        get => _isAnswering;
        private set
        {
            if (!Set(ref _isAnswering, value)) return;
            SendCommand.RaiseCanExecuteChanged();
            StopCommand.RaiseCanExecuteChanged();
            ClearCommand.RaiseCanExecuteChanged();
            Raise(nameof(CanSend));
        }
    }

    public bool CanSend => !_isAnswering && !string.IsNullOrWhiteSpace(_input) && _service.State != AiState.Failed;

    // ── state shown in the panel ──
    public AiState State => _service.State;
    public bool IsDownloading => _service.State is AiState.Downloading or AiState.Verifying;
    public bool IsFailed => _service.State == AiState.Failed;
    public bool HasMessages => Messages.Count > 0;
    public bool ShowWelcome => !HasMessages && !IsDownloading && !IsFailed;
    public double DownloadFraction => _service.Progress.Fraction;
    public string? ErrorText => _service.Error;

    public string DownloadText => _service.State == AiState.Verifying
        ? "Conferindo o arquivo…"
        : $"{Math.Round(DownloadFraction * 100)}% · {Format.Bytes((ulong)_service.Progress.Received)} de {Format.Bytes((ulong)_service.Model.SizeBytes)}";

    public string EngineText => _service.State switch
    {
        AiState.Loading => "Carregando a IA…",
        AiState.Ready => $"{_service.Model.DisplayName} · no seu PC ({(_service.UsingGpu ? "placa de vídeo" : "processador")}) · sem internet",
        _ => $"{_service.Model.DisplayName} · roda no seu PC, sem internet",
    };

    /// <summary>The tab became visible: get the model ready (downloads it the first time).</summary>
    public void OnShown()
    {
        if (_service.State is AiState.NotDownloaded or AiState.Idle) _ = _service.PrepareAsync();
    }

    private async void Send()
    {
        var question = _input.Trim();
        if (question.Length == 0 || _isAnswering) return;
        Input = string.Empty;
        var answer = await AskAsync(question, CancellationToken.None);
        // With the voice assistant on, typed questions are answered aloud too.
        if (_voice is { IsRunning: true } && !string.IsNullOrWhiteSpace(answer)) await _voice.SayAsync(answer);
    }

    /// <summary>
    /// Asks the local AI, showing the exchange as chat bubbles, and returns the final answer
    /// (used by the text box and by the voice assistant).
    /// </summary>
    public async Task<string> AskAsync(string question, CancellationToken externalCt)
    {
        question = question.Trim();
        if (question.Length == 0) return string.Empty;
        if (_isAnswering) _answerCts?.Cancel();
        while (_isAnswering) await Task.Delay(50, externalCt);

        var history = Messages
            .Where(m => !m.IsStreaming && !string.IsNullOrWhiteSpace(m.Text))
            .Select(m => new ChatTurn(m.IsUser ? ChatRole.User : ChatRole.Assistant, m.Text))
            .ToList();

        Messages.Add(new ChatBubble(true, question));
        var answer = new ChatBubble(false, string.Empty, streaming: true);
        Messages.Add(answer);
        RaiseState();
        ContentGrew?.Invoke(this, EventArgs.Empty);

        IsAnswering = true;
        var cts = _answerCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        var raw = new System.Text.StringBuilder();
        try
        {
            await foreach (var piece in _service.AskAsync(history, question, cts.Token))
            {
                raw.Append(piece);
                answer.Text = LocalChat.CleanAnswer(raw.ToString());
                ContentGrew?.Invoke(this, EventArgs.Empty);
            }
            if (answer.Text.Length == 0)
                answer.Text = _service.State == AiState.Failed ? (_service.Error ?? "A IA não está disponível.") : "…";
        }
        catch (OperationCanceledException)
        {
            if (answer.Text.Length == 0) answer.Text = "(interrompido)";
        }
        catch (Exception ex)
        {
            Log.Error("Local AI answer failed.", ex);
            answer.Text = "Algo deu errado ao responder. Tente de novo.";
        }
        finally
        {
            answer.IsStreaming = false;
            IsAnswering = false;
            cts.Dispose();
            if (ReferenceEquals(_answerCts, cts)) _answerCts = null;
            RaiseState();
        }
        return answer.Text;
    }

    private void Clear()
    {
        Messages.Clear();
        RaiseState();
    }

    private void RaiseState()
    {
        foreach (var name in new[]
                 {
                     nameof(State), nameof(IsDownloading), nameof(IsFailed), nameof(HasMessages), nameof(ShowWelcome),
                     nameof(DownloadFraction), nameof(DownloadText), nameof(ErrorText), nameof(EngineText), nameof(CanSend),
                 })
        {
            Raise(name);
        }
        SendCommand.RaiseCanExecuteChanged();
        ClearCommand.RaiseCanExecuteChanged();
    }
}

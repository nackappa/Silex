using System.Diagnostics;
using System.Windows.Threading;
using Notchify.App.Mvvm;
using Notchify.Core.Diagnostics;

namespace Notchify.App.ViewModels;

public enum PowerAction
{
    None,
    Shutdown,
    Restart,
}

/// <summary>
/// Shut down / restart the PC. Never immediate: the user picks an action in a small menu,
/// then a short countdown runs that can be cancelled (or skipped with "Agora"). Notes and
/// settings are saved first. Uses a normal (not forced) Windows shutdown, so apps with
/// unsaved work can still ask the user.
/// </summary>
public sealed class PowerViewModel : ObservableObject
{
    public const int CountdownSeconds = 5;

    private readonly Action _beforePowerOff;
    private readonly DispatcherTimer _timer;
    private bool _isOpen;
    private PowerAction _pending;
    private int _secondsLeft;
    private string? _error;

    public PowerViewModel(Action beforePowerOff)
    {
        _beforePowerOff = beforePowerOff;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
        OpenCommand = new RelayCommand(() => IsOpen = !IsOpen);
        ShutdownCommand = new RelayCommand(() => Begin(PowerAction.Shutdown));
        RestartCommand = new RelayCommand(() => Begin(PowerAction.Restart));
        NowCommand = new RelayCommand(Fire, () => _pending != PowerAction.None);
        CancelCommand = new RelayCommand(Cancel);
    }

    /// <summary>Runs the action; returns false if Windows refused. Replaceable for tests.</summary>
    public Func<PowerAction, bool> Executor { get; set; } = Execute;

    public RelayCommand OpenCommand { get; }
    public RelayCommand ShutdownCommand { get; }
    public RelayCommand RestartCommand { get; }
    public RelayCommand NowCommand { get; }
    public RelayCommand CancelCommand { get; }

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (!Set(ref _isOpen, value)) return;
            if (!value) StopCountdown();
            Error = null;
            RaiseState();
        }
    }

    public PowerAction Pending => _pending;
    public bool IsChoosing => _isOpen && _pending == PowerAction.None;
    public bool IsCounting => _isOpen && _pending != PowerAction.None;
    public int SecondsLeft => _secondsLeft;

    public string CountdownText => _pending switch
    {
        PowerAction.Shutdown => $"Desligando em {_secondsLeft}…",
        PowerAction.Restart => $"Reiniciando em {_secondsLeft}…",
        _ => string.Empty,
    };

    public string? Error
    {
        get => _error;
        private set
        {
            if (Set(ref _error, value)) Raise(nameof(HasError));
        }
    }

    public bool HasError => _error is not null;

    public void Cancel()
    {
        StopCountdown();
        IsOpen = false;
    }

    private void Begin(PowerAction action)
    {
        _pending = action;
        _secondsLeft = CountdownSeconds;
        Error = null;
        _timer.Stop();
        _timer.Start();
        RaiseState();
    }

    private void Tick()
    {
        if (_pending == PowerAction.None) { _timer.Stop(); return; }
        _secondsLeft--;
        Raise(nameof(SecondsLeft));
        Raise(nameof(CountdownText));
        if (_secondsLeft <= 0) Fire();
    }

    private void Fire()
    {
        var action = _pending;
        StopCountdown();
        if (action == PowerAction.None) return;
        try
        {
            _beforePowerOff();
        }
        catch (Exception ex)
        {
            Log.Error("Saving before power off failed.", ex);
        }
        Log.Info($"Power action requested: {action}.");
        if (Executor(action))
        {
            IsOpen = false; // Windows takes over from here (or an app asks to save first)
        }
        else
        {
            Error = "O Windows não permitiu. Tente pelo menu Iniciar.";
            RaiseState();
        }
    }

    private void StopCountdown()
    {
        _timer.Stop();
        _pending = PowerAction.None;
        _secondsLeft = 0;
        RaiseState();
    }

    private void RaiseState()
    {
        Raise(nameof(Pending));
        Raise(nameof(IsChoosing));
        Raise(nameof(IsCounting));
        Raise(nameof(SecondsLeft));
        Raise(nameof(CountdownText));
        NowCommand.RaiseCanExecuteChanged();
    }

    private static bool Execute(PowerAction action)
    {
        try
        {
            // Normal shutdown (no /f): apps with unsaved work may still ask the user.
            var args = action == PowerAction.Restart ? "/r /t 0" : "/s /t 0";
            using var p = Process.Start(new ProcessStartInfo("shutdown.exe", args) { CreateNoWindow = true, UseShellExecute = false });
            return p is not null;
        }
        catch (Exception ex)
        {
            Log.Error("Power action failed.", ex);
            return false;
        }
    }
}

using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Silex.App.Platform;
using Silex.App.UI;
using Silex.App.ViewModels;
using Silex.Core;
using Silex.Core.Diagnostics;
using Silex.Core.Formatting;

namespace Silex.App;

public partial class App : Application
{
    private const string MutexName = @"Local\Silex.SingleInstance";
    private const string ShowEventName = @"Local\Silex.ShowPanel";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showWait;
    private AppServices? _services;
    private IslandWindow? _island;
    private TrayIcon? _tray;
    private SettingsWindow? _settingsWindow;
    private SettingsViewModel? _settingsVm;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Notchify -> Silex: move the old data and models before anything creates the new folders.
        var migration = AppPaths.MigrateFromLegacyName();
        Log.Initialize(AppPaths.LogDirectory);
        foreach (var note in migration) Log.Info(note);
        AutoStart.MigrateFromLegacyName();

        // Single instance: a second launch just opens the existing panel.
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var isFirst);
        if (!isFirst)
        {
            try
            {
                using var signal = EventWaitHandle.OpenExisting(ShowEventName);
                signal.Set();
            }
            catch { /* the other instance is still starting */ }
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Error("Unhandled exception (fatal).", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("Unobserved task exception.", args.Exception);
            args.SetObserved();
        };

        Format.Culture = CultureInfo.CurrentCulture;
        Log.Info($"Silex starting. OS {Environment.OSVersion}, .NET {Environment.Version}");

        try
        {
            _services = new AppServices(Dispatcher);
            _island = new IslandWindow(_services);
            _island.SettingsRequested += (_, _) => ShowSettings();
            _island.TimerNotification += (_, _) =>
            {
                if (_services.Settings.Current.TimerWindowsNotification)
                    _tray?.Notify("Timer concluído", "O tempo que você definiu acabou.");
            };
            _island.Show();

            _tray = new TrayIcon(
                togglePanel: () => _island.Toggle(),
                quickNote: () => _island.CreateQuickNote(),
                setPinned: pinned => _island.SetPinned(pinned),
                isPinned: () => _island.IsPinned,
                openSettings: ShowSettings,
                quit: Quit);

            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) =>
                Dispatcher.BeginInvoke(() => _island?.Expand(sticky: true)), null, Timeout.Infinite, executeOnlyOnce: false);

            _ = _services.Media.InitializeAsync();
            // Keep the Run-key entry in sync (e.g. after the app was moved).
            if (_services.Settings.Current.StartWithWindows) AutoStart.Set(true);
        }
        catch (Exception ex)
        {
            Log.Error("Fatal error during startup.", ex);
            MessageBox.Show($"O Silex não pôde ser iniciado.\n\n{ex.Message}\n\nDetalhes em: {Log.FilePath}",
                "Silex", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void ShowSettings()
    {
        if (_services is null) return;
        if (_settingsWindow is { IsLoaded: true })
        {
            _settingsWindow.Activate();
            return;
        }
        _settingsVm ??= new SettingsViewModel(_services.Settings, _services.Voice);
        _settingsWindow = new SettingsWindow(_settingsVm);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void Quit()
    {
        _island?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _showWait?.Unregister(null);
            _showEvent?.Dispose();
            _tray?.Dispose();
            _settingsVm?.Flush();
            _services?.Dispose();
            Log.Info("Silex stopped.");
        }
        catch (Exception ex)
        {
            Log.Error("Error during shutdown.", ex);
        }
        finally
        {
            try { _mutex?.ReleaseMutex(); } catch { /* not owned */ }
            _mutex?.Dispose();
        }
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // Log and keep running: a glitch in one widget must not take down the companion.
        Log.Error("Unhandled UI exception.", e.Exception);
        e.Handled = true;
    }
}

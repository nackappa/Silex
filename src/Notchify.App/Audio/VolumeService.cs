using System.Windows.Threading;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using Notchify.Core.Diagnostics;

namespace Notchify.App.Audio;

/// <summary>
/// The Windows master volume of the default output device (the same one as the taskbar
/// volume flyout). Follows changes made elsewhere (keyboard keys, Windows, other apps) and
/// switches automatically when the default device changes (headphones ↔ speakers).
/// All members are used on the UI thread; <see cref="Changed"/> is raised there too.
/// </summary>
public sealed class VolumeService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private AudioEndpointVolume? _endpoint;
    private Notifier? _notifier;
    private bool _disposed;

    public VolumeService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        try
        {
            _enumerator = new MMDeviceEnumerator();
            _notifier = new Notifier(() => _dispatcher.BeginInvoke(Attach));
            _enumerator.RegisterEndpointNotificationCallback(_notifier);
        }
        catch (Exception ex)
        {
            Log.Warn("Volume control unavailable.", ex);
        }
        Attach();
    }

    /// <summary>Raised (UI thread) when the level, mute state or device changes.</summary>
    public event EventHandler? Changed;

    public bool IsAvailable => _endpoint is not null;

    /// <summary>Master volume, 0..1.</summary>
    public double Volume
    {
        get
        {
            try { return _endpoint?.MasterVolumeLevelScalar ?? 0; }
            catch { return 0; }
        }
    }

    public bool IsMuted
    {
        get
        {
            try { return _endpoint?.Mute ?? false; }
            catch { return false; }
        }
    }

    public void SetVolume(double level)
    {
        if (_endpoint is null) return;
        try
        {
            level = Math.Clamp(level, 0, 1);
            _endpoint.MasterVolumeLevelScalar = (float)level;
            // Raising the volume while muted unmutes, like the Windows flyout.
            if (level > 0 && _endpoint.Mute) _endpoint.Mute = false;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not set the volume.", ex);
        }
    }

    public void Step(double delta) => SetVolume(Volume + delta);

    public void ToggleMute()
    {
        if (_endpoint is null) return;
        try { _endpoint.Mute = !_endpoint.Mute; }
        catch (Exception ex) { Log.Warn("Could not toggle mute.", ex); }
    }

    private void Attach()
    {
        if (_disposed || _enumerator is null) return;
        Detach();
        try
        {
            if (!_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                Changed?.Invoke(this, EventArgs.Empty);
                return;
            }
            _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            _endpoint = _device.AudioEndpointVolume;
            _endpoint.OnVolumeNotification += OnNotification;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not open the output device for volume control.", ex);
            Detach();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Detach()
    {
        if (_endpoint is not null)
        {
            try { _endpoint.OnVolumeNotification -= OnNotification; } catch { /* device gone */ }
        }
        _endpoint = null;
        _device?.Dispose();
        _device = null;
    }

    // Arrives on a COM thread.
    private void OnNotification(AudioVolumeNotificationData data) =>
        _dispatcher.BeginInvoke(() => Changed?.Invoke(this, EventArgs.Empty));

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Detach();
        try
        {
            if (_notifier is not null) _enumerator?.UnregisterEndpointNotificationCallback(_notifier);
        }
        catch { /* ignore */ }
        _enumerator?.Dispose();
        _enumerator = null;
    }

    private sealed class Notifier : IMMNotificationClient
    {
        private readonly Action _onChange;
        public Notifier(Action onChange) => _onChange = onChange;

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render && role == Role.Multimedia) _onChange();
        }

        public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
        public void OnDeviceAdded(string pwstrDeviceId) { }
        public void OnDeviceRemoved(string deviceId) { }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}

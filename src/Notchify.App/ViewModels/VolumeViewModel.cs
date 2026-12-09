using Notchify.App.Audio;
using Notchify.App.Mvvm;
using Notchify.Core.Audio;

namespace Notchify.App.ViewModels;

/// <summary>Binds the Windows master volume to the slider and mute button.</summary>
public sealed class VolumeViewModel : ObservableObject
{
    private readonly VolumeService _service;
    private double _level;
    private bool _muted;

    public VolumeViewModel(VolumeService service)
    {
        _service = service;
        ToggleMuteCommand = new RelayCommand(() => _service.ToggleMute());
        _service.Changed += (_, _) => Sync();
        Sync();
    }

    public RelayCommand ToggleMuteCommand { get; }

    public bool IsAvailable => _service.IsAvailable;

    private bool _enabled = true;

    /// <summary>User setting: show the volume controls.</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (Set(ref _enabled, value)) Raise(nameof(IsShown));
        }
    }

    public bool IsShown => _enabled && IsAvailable;

    /// <summary>0..1, two-way bound to the slider.</summary>
    public double Level
    {
        get => _level;
        set
        {
            value = Math.Clamp(value, 0, 1);
            if (Math.Abs(value - _level) < 0.0005) return;
            _level = value;
            _service.SetVolume(value);
            _muted = _service.IsMuted; // raising the volume unmutes; show it right away
            RaiseAll();
        }
    }

    public bool IsMuted => _muted;
    public string Glyph => VolumeMath.Glyph(_level, _muted);
    public string PercentText => _muted ? "Mudo" : VolumeMath.Percent(_level) + "%";
    public string Tooltip => _muted ? "Ativar som" : "Silenciar";

    /// <summary>Mouse wheel: +/- 2 % per notch.</summary>
    public void Wheel(int notches)
    {
        if (!_service.IsAvailable || notches == 0) return;
        Level = VolumeMath.AfterWheel(_service.Volume, notches);
    }

    private void Sync()
    {
        var level = _service.Volume;
        var muted = _service.IsMuted;
        // Ignore our own echo (tiny float differences) so a dragged slider never jitters.
        if (Math.Abs(level - _level) < 0.004 && muted == _muted && IsAvailable == _wasAvailable) return;
        _level = level;
        _muted = muted;
        _wasAvailable = IsAvailable;
        RaiseAll();
    }

    private bool _wasAvailable;

    private void RaiseAll()
    {
        Raise(nameof(Level));
        Raise(nameof(IsMuted));
        Raise(nameof(Glyph));
        Raise(nameof(PercentText));
        Raise(nameof(Tooltip));
        Raise(nameof(IsAvailable));
        Raise(nameof(IsShown));
    }
}

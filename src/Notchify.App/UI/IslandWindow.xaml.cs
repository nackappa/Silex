using System.Diagnostics;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Notchify.App.Audio;
using Notchify.App.Interop;
using Notchify.App.Platform;
using Notchify.App.UI.Controls;
using Notchify.Core;
using Notchify.Core.Animation;
using Notchify.Core.Audio;
using Notchify.Core.Diagnostics;
using Notchify.Core.Mascot;
using Notchify.Core.Settings;

namespace Notchify.App.UI;

/// <summary>
/// The floating capsule. Owns the frame loop that drives the capsule springs, the mascot
/// brain and the audio visualiser. Rendering is adaptive: a per-frame loop while anything
/// moves, and a cheap 20 Hz cursor poll when everything is still.
/// </summary>
public partial class IslandWindow : Window
{
    private enum CapsuleState { Collapsed, Peek, Expanded }

    // Geometry (DIPs).
    private const double CollapsedW = 112, CollapsedH = 38, PeekW = 290;
    private const double ExpandedW = 640, ExpandedH = 320, ExpandedRadius = 30, TopMargin = 6;
    private static readonly Size SmallHost = new(420, 70);
    private static readonly Size LargeHost = new(ExpandedW + 80, ExpandedH + 48);

    private readonly AppServices _services;
    private readonly MascotBrain _brain;
    private readonly SpringValue _w = new(CollapsedW), _h = new(CollapsedH);
    private readonly SmoothValue _contentOpacity = new(0), _peekOpacity = new(0);
    private readonly RectangleGeometry _contentClip = new();
    private readonly LevelSmoother _bars = new(LoopbackAudioService.BandCount);
    private readonly float[] _bandBuffer = new float[LoopbackAudioService.BandCount];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DispatcherTimer _idleTimer;
    private readonly DispatcherTimer _slowTimer;
    private readonly DispatcherTimer _mediaTimer;

    private CapsuleState _state = CapsuleState.Collapsed;
    private CapsuleState _lastOpenKind = CapsuleState.Expanded;
    private bool _pinned;
    private double _hoverTime, _leaveTime, _peekRemaining;
    private IntPtr _hwnd;
    private MonitorInfo? _monitor;
    private double _scale = 1;
    private Size _host = SmallHost;
    private Native.RECT _windowRect;
    private bool _rendering;
    private TimeSpan _lastRenderingTime;
    private double _lastTick;
    private double _quietTime;
    private Native.POINT _lastCursor;
    private bool _hidden;
    private string _tab = "Media";
    private int _slowTicks;
    private bool _typingMode;
    private IntPtr _previousForeground;
    private double _stickyRemaining;
    private bool _activatable;
    private UIElement? _currentPage;
    private bool _hovering;
    private readonly SmoothValue _speech = new(0);

    // Tucked: right-click slides the capsule up so only its lower rim peeks from the screen edge.
    private const double TuckedRim = 5, TuckedRimHover = 9;
    private bool _tucked;
    private readonly SpringValue _tuck = new(0);
    private readonly SmoothValue _rim = new(TuckedRim);

    public IslandWindow(AppServices services)
    {
        _services = services;
        _brain = new MascotBrain();
        InitializeComponent();
        DataContext = services.Panel;

        ExpandedContent.Clip = _contentClip;
        _idleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
        _idleTimer.Tick += (_, _) => OnIdleTick();
        _slowTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _slowTimer.Tick += (_, _) => OnSlowTick();
        // 10 Hz while the media page is visible: smooth progress and lyrics that change on time.
        _mediaTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        _mediaTimer.Tick += (_, _) => _services.Panel.Media.UpdateTimeline();

        _tucked = services.Settings.Current.Tucked;
        if (_tucked) _tuck.Snap(1);
        WireEvents();
        ApplySettings();
        SelectTab(_services.Settings.Current.LastTab, persist: false);
        ApplyLayout();
    }

    /// <summary>Asks the app to open the settings window.</summary>
    public event EventHandler? SettingsRequested;

    public bool IsPinned => _pinned;

    // ───────────────────────────── lifecycle ─────────────────────────────

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        // Tool window: no taskbar button, no Alt+Tab. No-activate: never steals focus.
        Native.AddExStyle(_hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
        PositionWindow();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _slowTimer.Start();
        _idleTimer.Start();
        _brain.React(MascotReaction.Poke); // a little hello
        RequestFrames();
    }

    protected override void OnClosed(EventArgs e)
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        StopFrames();
        _idleTimer.Stop();
        _slowTimer.Stop();
        _mediaTimer.Stop();
        base.OnClosed(e);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Dispatcher.BeginInvoke(DispatcherPriority.Background, PositionWindow);
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, PositionWindow);

    // ───────────────────────────── wiring ─────────────────────────────

    private void WireEvents()
    {
        foreach (var tab in new[] { TabMedia, TabSystem, TabNotes, TabTimer, TabAi })
            tab.Checked += (s, _) => SelectTab((string)((FrameworkElement)s!).Tag, persist: true);

        Capsule.MouseLeftButtonUp += (_, e) =>
        {
            if (_tucked && _state != CapsuleState.Expanded) SetTucked(false);
            else if (_state != CapsuleState.Expanded) Expand();
            e.Handled = true;
        };

        // Mouse wheel over the closed capsule: Windows volume, with a quick peek of the level.
        Capsule.MouseWheel += (_, e) =>
        {
            if (_state == CapsuleState.Expanded || !_services.Settings.Current.EnableVolume) return;
            var volume = _services.Panel.Volume;
            if (!volume.IsAvailable) return;
            volume.Wheel(Math.Sign(e.Delta) * Math.Max(1, Math.Abs(e.Delta) / Mouse.MouseWheelDeltaForOneLine));
            Peek("Volume " + volume.PercentText, volume.Glyph, 1.4);
            e.Handled = true;
        };

        // Right-click anywhere on the capsule/panel tucks it away (or brings it back).
        // Text fields keep their normal copy/paste menu.
        AddHandler(PreviewMouseRightButtonUpEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (FindAncestor<TextBoxBase>(e.OriginalSource as DependencyObject) is not null) return;
            SetTucked(!_tucked);
            e.Handled = true;
        }), handledEventsToo: true);
        MascotHit.MouseLeftButtonUp += (_, _) =>
        {
            _brain.React(MascotReaction.Poke);
            RequestFrames();
        };
        QuickNoteButton.Click += (_, _) => CreateQuickNote();
        SettingsButton.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);
        PinButton.Checked += (_, _) => SetPinned(true);
        PinButton.Unchecked += (_, _) => SetPinned(false);
        NotesPage.TypingRequested += (_, _) => EnterTypingMode();
        AiPage.TypingRequested += (_, _) => EnterTypingMode();

        // Any click into a text box: let the window take keyboard focus for typing.
        AddHandler(PreviewMouseDownEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (FindAncestor<TextBoxBase>(e.OriginalSource as DependencyObject) is not null) EnterTypingMode();
        }), handledEventsToo: true);

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                SetPinned(false);
                Collapse();
                e.Handled = true;
            }
        };
        Deactivated += (_, _) =>
        {
            _typingMode = false;
            RequestFrames();
        };

        var media = _services.Media;
        media.PlaybackStarted += (_, _) => { _brain.React(MascotReaction.MusicStarted); UpdateAudioDemand(); RequestFrames(); };
        media.TrackChanged += (_, _) => { _brain.React(MascotReaction.TrackChanged); RequestFrames(); };
        media.Changed += (_, _) => { UpdateAudioDemand(); RequestFrames(); };

        _services.Panel.Timer.Finished += (_, _) => OnTimerFinished();

        // Voice assistant: the mascot perks up at "Silex" and the panel shows the conversation.
        var voice = _services.Voice;
        // Spoken questions are answered "with the eyes": the capsule stays closed, the mascot
        // looks up while thinking and bobs with its voice while speaking. The exchange is still
        // kept in the AI tab's history.
        voice.WakeHeard += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            _brain.React(MascotReaction.Notification);
            RequestFrames();
        });
        voice.StateChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            switch (voice.State)
            {
                case Ai.VoiceState.Awake when _state != CapsuleState.Expanded:
                    Peek("Pode falar…", "", 7);   // only when it waits for the question
                    break;
                case Ai.VoiceState.Thinking or Ai.VoiceState.Speaking or Ai.VoiceState.Listening when _state == CapsuleState.Peek:
                    _peekRemaining = Math.Min(_peekRemaining, 0.4);
                    break;
            }
            RequestFrames();
        });
        _services.Settings.Changed += (_, _) => ApplySettings();
    }

    private void ApplySettings()
    {
        var s = _services.Settings.Current;
        s.ApplyTo(_brain.Settings);
        Motion.Speed = s.AnimationSpeed;
        _services.Voice.Voice = s.VoiceName;
        if (s.EnableVoice && s.EnableAi) _services.Voice.Start(); else _services.Voice.Stop();
        _services.Panel.Media.ApplySettings();
        CapsuleBrush.Opacity = s.CapsuleOpacity;
        _services.SystemMonitor.Interval = TimeSpan.FromSeconds(s.SystemRefreshSeconds);

        TabMedia.Visibility = Vis(s.EnableMedia);
        TabSystem.Visibility = Vis(s.EnableSystemMonitor);
        TabNotes.Visibility = Vis(s.EnableNotes);
        TabTimer.Visibility = Vis(s.EnableTimer);
        TabAi.Visibility = Vis(s.EnableAi);
        QuickNoteButton.Visibility = Vis(s.EnableNotes);
        PowerButton.Visibility = Vis(s.EnablePowerButton);
        _services.Panel.Volume.Enabled = s.EnableVolume;
        if (!s.EnablePowerButton) _services.Panel.Power.Cancel();
        if (!IsTabEnabled(_tab)) SelectTab(FirstEnabledTab() ?? "Media", persist: false);
        else UpdatePages();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MoveTabIndicator(animate: false));

        if (_hwnd != IntPtr.Zero)
        {
            var target = Monitors.Resolve(s.MonitorDeviceName);
            if (_monitor is null || target.DeviceName != _monitor.DeviceName) PositionWindow();
        }
        UpdateAudioDemand();
        RequestFrames();
    }

    // ───────────────────────────── window placement ─────────────────────────────

    private void PositionWindow()
    {
        if (_hwnd == IntPtr.Zero) return;
        try
        {
            _monitor = Monitors.Resolve(_services.Settings.Current.MonitorDeviceName);
            _scale = Monitors.ScaleOf(_monitor);
            var wpx = (int)Math.Round(_host.Width * _scale);
            var hpx = (int)Math.Round(_host.Height * _scale);
            var x = _monitor.Left + (_monitor.Width - wpx) / 2;
            var y = _monitor.Top;
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, x, y, wpx, hpx, Native.SWP_NOACTIVATE);
            Native.GetWindowRect(_hwnd, out _windowRect);
            ApplyLayout();
        }
        catch (Exception ex)
        {
            Log.Warn("Could not position the capsule.", ex);
        }
    }

    private void SetHost(Size size)
    {
        if (_host == size) return;
        _host = size;
        PositionWindow();
    }

    // ───────────────────────────── frame loop ─────────────────────────────

    /// <summary>Switch to per-frame updates (something is moving).</summary>
    private void RequestFrames()
    {
        _quietTime = 0;
        if (_rendering || _hidden || _hwnd == IntPtr.Zero) return;
        _rendering = true;
        _lastTick = _clock.Elapsed.TotalSeconds;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopFrames()
    {
        if (!_rendering) return;
        _rendering = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        // Rendering can fire more than once per frame; only step once per frame.
        if (e is RenderingEventArgs re)
        {
            if (re.RenderingTime == _lastRenderingTime) return;
            _lastRenderingTime = re.RenderingTime;
        }
        var dt = Step();
        var busy = Tick(dt);
        if (busy) _quietTime = 0;
        else if ((_quietTime += dt) > 0.5) StopFrames();
    }

    private void OnIdleTick()
    {
        if (_rendering || _hidden || _hwnd == IntPtr.Zero) return;
        if (Tick(Step())) RequestFrames();
    }

    private double Step()
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(now - _lastTick, 0, 0.1);
        _lastTick = now;
        return dt;
    }

    /// <summary>One simulation step. Returns true while anything is animating.</summary>
    private bool Tick(double dt)
    {
        Native.GetCursorPos(out var cursorPx);
        var moved = cursorPx.X != _lastCursor.X || cursorPx.Y != _lastCursor.Y;
        var dxPx = cursorPx.X - _lastCursor.X;
        var dyPx = cursorPx.Y - _lastCursor.Y;
        var speed = dt > 0 ? Math.Sqrt(dxPx * dxPx + dyPx * dyPx) / _scale / dt : 0;
        _lastCursor = cursorPx;
        var cursor = new Point((cursorPx.X - _windowRect.Left) / _scale, (cursorPx.Y - _windowRect.Top) / _scale);

        var rect = CapsuleRect();
        var hitRect = rect;
        hitRect.Inflate(_state == CapsuleState.Expanded ? 12 : 4, _state == CapsuleState.Expanded ? 12 : 4);
        var inside = hitRect.Contains(cursor);
        // Tucked (and not showing a notification): hovering the rim only nudges it, never expands.
        var tucked = _tucked && _state == CapsuleState.Collapsed;
        _hovering = inside && _state == CapsuleState.Collapsed && !tucked;
        UpdateState(inside && !tucked, dt);
        if (moved || _state != CapsuleState.Expanded) UpdateActivatable();

        // Capsule springs.
        var speedFactor = _services.Settings.Current.AnimationSpeed;
        var (tw, th) = TargetSize();
        _w.Target = tw;
        _h.Target = th;
        var expanding = _state == CapsuleState.Expanded;
        var spring = (expanding ? MotionTokens.CapsuleExpand : MotionTokens.CapsuleCollapse).Faster(speedFactor);
        // Peek is a small hop sideways: a touch bouncier than collapsing.
        if (_state == CapsuleState.Peek) spring = MotionTokens.CapsuleExpand.Faster(speedFactor * 1.25);
        var anim = _w.Update(dt, spring);
        anim |= _h.Update(dt, spring);
        _contentOpacity.Target = expanding ? 1 : 0;
        anim |= _contentOpacity.Update(dt, (expanding ? 0.14 : 0.04) / speedFactor);
        _peekOpacity.Target = _state == CapsuleState.Peek ? 1 : 0;
        anim |= _peekOpacity.Update(dt, 0.08 / speedFactor);
        var tuckNow = _tucked && _state == CapsuleState.Collapsed;
        _tuck.Target = tuckNow ? 1 : 0;
        anim |= _tuck.Update(dt, (tuckNow ? MotionTokens.CapsuleCollapse : MotionTokens.CapsuleExpand).Faster(speedFactor), 0.002);
        _rim.Target = tuckNow && inside ? TuckedRimHover : TuckedRim;
        anim |= _rim.Update(dt, 0.07 / speedFactor, 0.01);
        ApplyLayout();

        if (!anim && _state != CapsuleState.Expanded && _host != SmallHost) SetHost(SmallHost);

        // Real audio: visualiser bars and the mascot's dancing.
        double bass = 0;
        var audioActive = _services.Audio.IsCapturing;
        if (audioActive) _services.Audio.ReadBands(_bandBuffer, out bass);
        else Array.Clear(_bandBuffer);
        if (expanding && _tab == "Media")
        {
            anim |= _bars.Update(_bandBuffer, dt);
            MediaPage.VisualizerView.SetLevels(_bars.Values);
        }

        // Mascot (it also "talks" while the voice assistant answers).
        var voiceState = _services.Voice.State;
        _speech.Target = voiceState == Ai.VoiceState.Speaking ? _services.Voice.OutputLevel : 0;
        _speech.Update(dt, 0.05);
        var center = MascotCenter();
        var leftEye = new Point(center.X - MascotGeometry.EyeSpacing, center.Y);
        var rightEye = new Point(center.X + MascotGeometry.EyeSpacing, center.Y);
        var input = new MascotInput
        {
            LeftEyeToCursor = new Vec(cursor.X - leftEye.X, cursor.Y - leftEye.Y),
            RightEyeToCursor = new Vec(cursor.X - rightEye.X, cursor.Y - rightEye.Y),
            CursorSpeed = speed,
            CursorMoved = moved,
            DistanceToCapsule = DistanceTo(rect, cursor),
            Hovering = inside,
            Expanded = expanding,
            SystemIdleSeconds = Native.SystemIdleSeconds(),
            MediaPlaying = _services.Media.Current.IsPlaying,
            AudioBass = bass,
            AssistantThinking = voiceState == Ai.VoiceState.Thinking,
            AssistantSpeaking = voiceState == Ai.VoiceState.Speaking,
            SpeechLevel = _speech.Value,
        };
        Mascot.Frame = _brain.Update(dt, input, out var mascotAnimating);

        return anim || mascotAnimating || moved || (audioActive && _services.Media.Current.IsPlaying) || _state == CapsuleState.Peek
               || voiceState is Ai.VoiceState.Thinking or Ai.VoiceState.Speaking;
    }

    private void UpdateState(bool inside, double dt)
    {
        var s = _services.Settings.Current;
        if (_state == CapsuleState.Expanded)
        {
            var typing = _typingMode && IsActive && Keyboard.FocusedElement is TextBoxBase;
            if (inside) _stickyRemaining = 0;
            else if (_stickyRemaining > 0) _stickyRemaining -= dt;
            // The power menu stays on screen until the user decides (or cancels).
            var keepOpen = _pinned || inside || typing || Mouse.Captured is not null || _stickyRemaining > 0
                           || _services.Panel.Power.IsOpen;
            if (keepOpen)
            {
                _leaveTime = 0;
            }
            else
            {
                _leaveTime += dt;
                if (_leaveTime * 1000 >= s.CollapseDelayMs) Collapse();
            }
            return;
        }

        if (inside && !Native.IsMouseButtonDown())
        {
            _hoverTime += dt;
            if (s.ExpandMode == ExpandMode.Hover && _hoverTime * 1000 >= s.HoverDelayMs) Expand();
        }
        else
        {
            _hoverTime = 0;
        }

        if (_state == CapsuleState.Peek && !inside)
        {
            _peekRemaining -= dt;
            if (_peekRemaining <= 0) _state = CapsuleState.Collapsed;
        }
    }

    // ───────────────────────────── layout ─────────────────────────────

    private (double W, double H) TargetSize() => _state switch
    {
        CapsuleState.Expanded => (ExpandedW, ExpandedH),
        CapsuleState.Peek => (PeekW, CollapsedH),
        _ => _hovering ? (CollapsedW + 10, CollapsedH + 2) : (CollapsedW, CollapsedH),
    };

    private Rect CapsuleRect()
    {
        var w = Math.Max(1, _w.Value);
        var h = Math.Max(1, _h.Value);
        // Tucking lifts the capsule above the screen edge, leaving only its rim visible.
        var lift = _tuck.Value * (h + TopMargin - _rim.Value);
        return new Rect(_host.Width / 2 - w / 2, TopMargin - lift, w, h);
    }

    private double ExpansionProgress() => MathX.InverseLerp(CollapsedH, ExpandedH, _h.Value);

    private Point MascotCenter()
    {
        var r = CapsuleRect();
        if (_lastOpenKind == CapsuleState.Peek)
        {
            var k = MathX.InverseLerp(CollapsedW, PeekW, r.Width);
            return new Point(MathX.Lerp(r.Left + r.Width / 2, r.Left + 42, k), r.Top + r.Height / 2);
        }
        var kw = MathX.InverseLerp(CollapsedW, ExpandedW, r.Width);
        var kh = ExpansionProgress();
        return new Point(MathX.Lerp(r.Left + r.Width / 2, r.Left + 54, kw), MathX.Lerp(r.Top + r.Height / 2, r.Top + 29, kh));
    }

    private void ApplyLayout()
    {
        var r = CapsuleRect();
        var p = ExpansionProgress();
        var radius = Math.Min(r.Height / 2, MathX.Lerp(CollapsedH / 2, ExpandedRadius, p));

        Canvas.SetLeft(Capsule, r.Left);
        Canvas.SetTop(Capsule, r.Top);
        Capsule.Width = r.Width;
        Capsule.Height = r.Height;
        Capsule.CornerRadius = new CornerRadius(radius);

        // Expanded content stays put; the growing capsule reveals it through a clip.
        var exLeft = _host.Width / 2 - ExpandedW / 2;
        Canvas.SetLeft(ExpandedContent, exLeft);
        Canvas.SetTop(ExpandedContent, TopMargin);
        _contentClip.Rect = new Rect(r.Left - exLeft, 0, r.Width, r.Height);
        _contentClip.RadiusX = radius;
        _contentClip.RadiusY = radius;
        var opacity = _contentOpacity.Value * MathX.SmoothStep(0.4, 0.92, p);
        ExpandedContent.Opacity = opacity;
        ContentShift.Y = (1 - opacity) * -8;
        var contentScale = 0.965 + 0.035 * opacity;
        ContentScale.ScaleX = contentScale;
        ContentScale.ScaleY = contentScale;
        var showContent = opacity > 0.002 || _state == CapsuleState.Expanded;
        if (ExpandedContent.Visibility == Visibility.Visible != showContent)
            ExpandedContent.Visibility = showContent ? Visibility.Visible : Visibility.Collapsed;

        // Peek label.
        var peekK = MathX.InverseLerp(CollapsedW, PeekW, r.Width);
        var peekOpacity = _lastOpenKind == CapsuleState.Peek ? _peekOpacity.Value * MathX.SmoothStep(0.55, 1, peekK) : 0;
        PeekContent.Opacity = peekOpacity;
        var showPeek = peekOpacity > 0.002;
        if (PeekContent.Visibility == Visibility.Visible != showPeek)
            PeekContent.Visibility = showPeek ? Visibility.Visible : Visibility.Collapsed;
        Canvas.SetLeft(PeekContent, r.Left + 76 - (1 - peekOpacity) * 10);
        Canvas.SetTop(PeekContent, r.Top);

        // Mascot.
        var c = MascotCenter();
        Canvas.SetLeft(Mascot, c.X - Mascot.Width / 2);
        Canvas.SetTop(Mascot, c.Y - Mascot.Height / 2);
    }

    // ───────────────────────────── state changes ─────────────────────────────

    /// <param name="sticky">Opened from the tray/keyboard: stay open until the cursor visits the panel (or a few seconds pass).</param>
    public void Expand(bool sticky = false)
    {
        if (_tucked) SetTucked(false);
        if (sticky) _stickyRemaining = 8;
        if (_state == CapsuleState.Expanded) return;
        _state = CapsuleState.Expanded;
        _lastOpenKind = CapsuleState.Expanded;
        _leaveTime = 0;
        _hoverTime = 0;
        SetHost(LargeHost);
        _services.Panel.Clock.Update();
        _services.Panel.Notes.Refresh();
        UpdatePageActivity();
        // Coordinated entrance: the capsule grows, then the page glides in slightly after.
        if (_currentPage is not null) Motion.Enter(_currentPage, dy: 10, delay: 0.07 / Math.Max(0.25, Motion.Speed));
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => MoveTabIndicator(animate: false));
        RequestFrames();
    }

    public void Collapse()
    {
        if (_state == CapsuleState.Collapsed) return;
        var wasExpanded = _state == CapsuleState.Expanded;
        _state = CapsuleState.Collapsed;
        _services.Panel.Power.Cancel(); // never leave a shutdown countdown running out of sight
        _hoverTime = 0;
        if (wasExpanded)
        {
            _services.Panel.Notes.OnPanelClosed();
            LeaveTypingMode();
        }
        Native.AddExStyle(_hwnd, Native.WS_EX_NOACTIVATE);
        _activatable = false;
        UpdatePageActivity();
        RequestFrames();
    }

    public void Toggle()
    {
        if (_state == CapsuleState.Expanded) Collapse(); else Expand(sticky: true);
    }

    public void ShowTab(string tab)
    {
        SelectTab(tab, persist: true);
        Expand(sticky: true);
    }

    public void CreateQuickNote()
    {
        if (!_services.Settings.Current.EnableNotes) return;
        Expand(sticky: true);
        SelectTab("Notes", persist: true);
        _services.Panel.Notes.CreateNote();
    }

    /// <summary>Slides the capsule up to a thin rim at the top of the screen (or back down).</summary>
    public void SetTucked(bool tucked)
    {
        if (_tucked == tucked) return;
        _tucked = tucked;
        if (tucked)
        {
            if (_pinned) SetPinned(false);
            Collapse();
        }
        else
        {
            _brain.React(MascotReaction.Poke); // a little hello on the way back
        }
        _services.Settings.Current.Tucked = tucked;
        _services.SaveSettings();
        RequestFrames();
    }

    public bool IsTucked => _tucked;

    public void SetPinned(bool pinned)
    {
        _pinned = pinned;
        if (PinButton.IsChecked != pinned) PinButton.IsChecked = pinned;
        PinButton.Content = pinned ? "" : "";
        if (pinned) Expand();
        RequestFrames();
    }

    private void Peek(string text, string glyph, double seconds)
    {
        if (_state == CapsuleState.Expanded) return;
        PeekText.Text = text;
        PeekGlyph.Text = glyph;
        _state = CapsuleState.Peek;
        _lastOpenKind = CapsuleState.Peek;
        _peekRemaining = seconds;
        RequestFrames();
    }

    private void OnTimerFinished()
    {
        var s = _services.Settings.Current;
        _brain.React(MascotReaction.TimerFinished);
        if (s.PeekOnEvents && _state != CapsuleState.Expanded) Peek("Tempo esgotado", "", 8);
        if (s.TimerSound)
        {
            try { SystemSounds.Exclamation.Play(); } catch { /* no sound device */ }
        }
        TimerNotification?.Invoke(this, EventArgs.Empty);
        RequestFrames();
    }

    /// <summary>Raised when the timer finishes (the app shows a Windows notification).</summary>
    public event EventHandler? TimerNotification;

    // ───────────────────────────── tabs ─────────────────────────────

    private bool IsTabEnabled(string tab)
    {
        var s = _services.Settings.Current;
        return tab switch
        {
            "Media" => s.EnableMedia,
            "System" => s.EnableSystemMonitor,
            "Notes" => s.EnableNotes,
            "Timer" => s.EnableTimer,
            "Ai" => s.EnableAi,
            _ => false,
        };
    }

    private string? FirstEnabledTab() => new[] { "Media", "System", "Notes", "Timer", "Ai" }.FirstOrDefault(IsTabEnabled);

    private void SelectTab(string tab, bool persist)
    {
        if (!IsTabEnabled(tab)) tab = FirstEnabledTab() ?? tab;
        _tab = tab;
        var radio = tab switch
        {
            "System" => TabSystem,
            "Notes" => TabNotes,
            "Timer" => TabTimer,
            "Ai" => TabAi,
            _ => TabMedia,
        };
        if (radio.IsChecked != true) radio.IsChecked = true;
        UpdatePages(animate: _state == CapsuleState.Expanded);
        MoveTabIndicator(animate: _state == CapsuleState.Expanded);
        if (persist && _services.Settings.Current.LastTab != tab)
        {
            _services.Settings.Current.LastTab = tab;
            _services.SaveSettings();
        }
    }

    private UIElement[] Pages => new UIElement[] { MediaPage, SystemPage, NotesPage, TimerPage, AiPage, NothingEnabled };

    private UIElement PageFor(string tab) => tab switch
    {
        "System" => SystemPage,
        "Notes" => NotesPage,
        "Timer" => TimerPage,
        "Ai" => AiPage,
        _ => MediaPage,
    };

    /// <summary>Shows the page of the current tab; when animated, pages cross-fade and slide in the direction of travel.</summary>
    private void UpdatePages(bool animate = false)
    {
        var target = FirstEnabledTab() is not null ? PageFor(_tab) : NothingEnabled;
        var previous = _currentPage;
        _currentPage = target;

        if (!animate || previous is null || ReferenceEquals(previous, target) || ExpandedContent.Visibility != Visibility.Visible)
        {
            foreach (var page in Pages)
            {
                var show = ReferenceEquals(page, target);
                page.Visibility = Vis(show);
                if (show && !ReferenceEquals(previous, target)) Motion.Reset(page);
            }
        }
        else
        {
            var direction = Math.Sign(Array.IndexOf(Pages, target) - Array.IndexOf(Pages, previous));
            var old = previous;
            Motion.Exit(old, () =>
            {
                if (!ReferenceEquals(_currentPage, old)) old.Visibility = Visibility.Collapsed;
            }, dy: 0, dx: -direction * 10);
            target.Visibility = Visibility.Visible;
            Motion.Enter(target, dy: 0, dx: direction * 16);
        }
        UpdatePageActivity();
    }

    /// <summary>Slides the selected-tab pill under the checked tab.</summary>
    private void MoveTabIndicator(bool animate)
    {
        var radio = new[] { TabMedia, TabSystem, TabNotes, TabTimer, TabAi }.FirstOrDefault(r => r.IsChecked == true && r.IsVisible);
        if (radio is null || !TabStrip.IsVisible)
        {
            TabIndicator.Visibility = radio is null && TabStrip.IsLoaded ? Visibility.Hidden : TabIndicator.Visibility;
            return;
        }
        TabIndicator.Visibility = Visibility.Visible;
        var x = radio.TranslatePoint(new Point(0, 0), TabStrip).X;
        if (animate) Motion.Animate(TabIndicatorShift, TranslateTransform.XProperty, x, MotionTokens.Slow, Motion.Overshoot);
        else Motion.Set(TabIndicatorShift, TranslateTransform.XProperty, x);
    }

    /// <summary>Only the visible page does work (sampling, timeline updates...).</summary>
    private void UpdatePageActivity()
    {
        var open = _state == CapsuleState.Expanded && !_hidden;
        var s = _services.Settings.Current;
        _services.SystemMonitor.Active = open && _tab == "System" && s.EnableSystemMonitor;
        _services.Panel.Timer.IsVisible = open && _tab == "Timer";
        var mediaVisible = open && _tab == "Media";
        if (mediaVisible && !_mediaTimer.IsEnabled)
        {
            _services.Panel.Media.UpdateTimeline();
            _mediaTimer.Start();
        }
        else if (!mediaVisible && _mediaTimer.IsEnabled)
        {
            _mediaTimer.Stop();
        }
        if (!mediaVisible) _bars.Reset();
        UpdateAudioDemand();
    }

    private void UpdateAudioDemand()
    {
        var s = _services.Settings.Current;
        var playing = _services.Media.Current.IsPlaying;
        var visualizer = _state == CapsuleState.Expanded && _tab == "Media" && s.EnableMedia && s.EnableVisualizer;
        var dance = s.DanceToMusic && playing;
        _services.Audio.Demand = !_hidden && (visualizer || dance);
    }

    // ───────────────────────────── focus handling ─────────────────────────────

    /// <summary>
    /// The capsule is normally WS_EX_NOACTIVATE, so clicks never steal focus. While the cursor
    /// is over a text field (or the notes page) the style is lifted, so a click there activates
    /// the window natively and the keyboard works. Windows refuses programmatic focus grabs from
    /// no-activate windows, so this is the reliable way to accept typing.
    /// </summary>
    private void UpdateActivatable()
    {
        var want = _state == CapsuleState.Expanded && (_typingMode && IsActive || WantsKeyboardAtCursor());
        if (want == _activatable) return;
        _activatable = want;
        if (want)
        {
            Native.RemoveExStyle(_hwnd, Native.WS_EX_NOACTIVATE);
            var foreground = Native.GetForegroundWindow();
            if (foreground != _hwnd) _previousForeground = foreground;
        }
        else
        {
            Native.AddExStyle(_hwnd, Native.WS_EX_NOACTIVATE);
        }
    }

    private bool WantsKeyboardAtCursor()
    {
        Native.GetCursorPos(out var p);
        var local = new Point((p.X - _windowRect.Left) / _scale, (p.Y - _windowRect.Top) / _scale);
        if (InputHitTest(local) is not DependencyObject hit) return false;
        return FindAncestor<TextBoxBase>(hit) is not null
               || IsWithin(hit, QuickNoteButton)
               || (NotesPage.IsVisible && IsWithin(hit, NotesPage))
               || (TimerPage.IsVisible && FindAncestor<TextBoxBase>(hit) is not null)
               || (AiPage.IsVisible && IsWithin(hit, AiPage));
    }

    private static bool IsWithin(DependencyObject hit, DependencyObject container)
    {
        for (var d = hit; d is not null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (ReferenceEquals(d, container)) return true;
        return false;
    }

    /// <summary>Lets the window receive keyboard input (only when the user clicks into a text field).</summary>
    private void EnterTypingMode()
    {
        if (_hwnd == IntPtr.Zero) return;
        _typingMode = true;
        Native.RemoveExStyle(_hwnd, Native.WS_EX_NOACTIVATE);
        if (!IsActive)
        {
            var foreground = Native.GetForegroundWindow();
            if (foreground != _hwnd) _previousForeground = foreground;
            Native.ForceForeground(_hwnd);
            Activate();
        }
    }

    private void LeaveTypingMode()
    {
        _typingMode = false;
        if (_hwnd == IntPtr.Zero) return;
        Keyboard.ClearFocus();
        Native.AddExStyle(_hwnd, Native.WS_EX_NOACTIVATE);
        // Hand the keyboard back to whatever the user was using before typing a note.
        if (IsActive && _previousForeground != IntPtr.Zero) Native.SetForegroundWindow(_previousForeground);
        _previousForeground = IntPtr.Zero;
    }

    // ───────────────────────────── periodic work ─────────────────────────────

    private void OnSlowTick()
    {
        _slowTicks++;
        if (_state == CapsuleState.Expanded) _services.Panel.Clock.Update();
        if (_hwnd == IntPtr.Zero || _monitor is null) return;

        var s = _services.Settings.Current;
        var shouldHide = s.HideInFullscreen && !_pinned && _state != CapsuleState.Expanded
                         && FullscreenDetector.IsFullscreenActive(_monitor, _hwnd);
        if (shouldHide != _hidden) SetHidden(shouldHide);

        if (!_hidden && _slowTicks % 2 == 0)
        {
            // Other topmost windows (taskbar, overlays) may climb above us; quietly re-assert.
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
            Native.GetWindowRect(_hwnd, out _windowRect);
        }
        UpdateAudioDemand();
    }

    private void SetHidden(bool hidden)
    {
        _hidden = hidden;
        _services.Voice.Paused = hidden; // no listening during fullscreen games and videos
        if (hidden)
        {
            StopFrames();
            Collapse();
            Visibility = Visibility.Hidden;
        }
        else
        {
            Visibility = Visibility.Visible;
            Native.AddExStyle(_hwnd, Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            PositionWindow();
            RequestFrames();
        }
        UpdatePageActivity();
    }

    // ───────────────────────────── helpers ─────────────────────────────

    private static Visibility Vis(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private static double DistanceTo(Rect r, Point p)
    {
        var dx = Math.Max(Math.Max(r.Left - p.X, 0), p.X - r.Right);
        var dy = Math.Max(Math.Max(r.Top - p.Y, 0), p.Y - r.Bottom);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null)
        {
            if (d is T match) return match;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }
}

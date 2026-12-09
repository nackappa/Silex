using Notchify.Core.Animation;

namespace Notchify.Core.Mascot;

/// <summary>
/// The mascot's "brain": combines behaviours, gaze, blinking and reactions into a
/// smoothly animated <see cref="MascotFrame"/>. Pure logic, deterministic given a seed,
/// and independent of the UI framework.
/// </summary>
public sealed class MascotBrain
{
    private const double FollowCursorGrace = 2.6;   // keep looking at a still cursor this long

    private readonly Random _random;
    private readonly List<IMascotBehavior> _behaviors = new();
    private readonly MascotContext _context = new();
    private readonly BlinkScheduler _blink;

    private readonly EyeSprings _leftShape, _rightShape;
    private readonly SpringValue _gazeX = new(0), _gazeY = new(0);
    private readonly SmoothValue _lagX = new(0), _lagY = new(0);   // the right eye trails a touch behind
    private readonly SmoothValue _dance = new(0);
    private readonly Jitter _jitterL, _jitterR;

    private double _time;
    private double _lastCursorMove = double.NegativeInfinity;
    private Vec _wanderTarget = new(0, 0.3);
    private double _nextWanderAt;
    private ActiveReaction? _reaction;
    private bool _wasAsleep;

    public MascotBrain(MascotSettings? settings = null, int? seed = null)
    {
        Settings = settings ?? new MascotSettings();
        _random = seed.HasValue ? new Random(seed.Value) : new Random();
        _blink = new BlinkScheduler(_random);
        var neutral = ExpressionLibrary.Get(Expression.Neutral);
        _leftShape = new EyeSprings(neutral.Left);
        _rightShape = new EyeSprings(neutral.Right);
        _jitterL = new Jitter(_random);
        _jitterR = new Jitter(_random);

        Register(new ReactionBehavior());
        Register(new AssistantBehavior());
        Register(new SleepBehavior());
        Register(new ProximityBehavior());
        Register(new StartleBehavior());
        Register(new MusicMoodBehavior());
        Register(new IdleQuirkBehavior(_random));
        Register(new IdleBehavior());
    }

    public MascotSettings Settings { get; set; }
    public Expression CurrentExpression { get; private set; } = Expression.Neutral;
    public string ActiveBehavior { get; private set; } = "Idle";
    public double Time => _time;
    public int BlinkCount => _blink.BlinkCount;
    public ActiveReaction? Reaction => _reaction;

    /// <summary>Adds a behaviour. Behaviours are evaluated from highest to lowest priority.</summary>
    public void Register(IMascotBehavior behavior)
    {
        _behaviors.Add(behavior);
        _behaviors.Sort((a, b) => b.Priority.CompareTo(a.Priority));
    }

    public void React(MascotReaction kind)
    {
        _reaction = new ActiveReaction(kind, _time, ReactionBehavior.DurationOf(kind));
        if (kind is MascotReaction.Wake or MascotReaction.TimerFinished)
            _blink.TriggerNow(_time);
    }

    public MascotFrame Update(double dt, in MascotInput input, out bool animating)
    {
        dt = Math.Clamp(dt, 0, 0.1);
        _time += dt;
        var speed = Math.Clamp(Settings.AnimationSpeed, 0.25, 3);

        if (input.CursorMoved) _lastCursorMove = _time;
        if (_reaction is not null && _reaction.IsOver(_time)) _reaction = null;

        _context.Time = _time;
        _context.Input = input;
        _context.Reaction = _reaction;
        _context.Settings = Settings;

        // 1. Pick the winning behaviour.
        var intent = new BehaviorIntent(Expression.Neutral);
        foreach (var behavior in _behaviors)
        {
            if (behavior.TryGetIntent(_context, out var candidate))
            {
                intent = candidate;
                ActiveBehavior = behavior.Name;
                break;
            }
        }

        var expression = Settings.IsEnabled(intent.Expression) ? intent.Expression : Expression.Neutral;
        var isAsleep = expression == Expression.Asleep;
        if (_wasAsleep && !isAsleep && input.SystemIdleSeconds < 1 && Settings.IsEnabled(Expression.Surprised))
        {
            // Woken up by the user: a short startled blink.
            _wasAsleep = false;
            React(MascotReaction.Wake);
        }
        _wasAsleep = isAsleep;
        CurrentExpression = expression;

        // 2. Morph both shapes towards the expression with soft springs.
        var pose = ExpressionLibrary.Get(expression);
        var drowsy = expression is Expression.Asleep or Expression.Sleepy;
        var shapeSpring = (drowsy ? MotionTokens.EyeShapeSleepy : MotionTokens.EyeShape).Faster(speed);
        var moving = _leftShape.Update(pose.Left, dt, shapeSpring);
        moving |= _rightShape.Update(pose.Right, dt, shapeSpring);

        // 3. Gaze: the whole face drifts a little towards what it looks at.
        ComputeGaze(intent, input, isAsleep, out var gazeL, out var gazeR);
        var gazeSpring = MotionTokens.EyeGaze.Faster(speed * (isAsleep ? 0.3 : 1));
        _gazeX.Target = (gazeL.X + gazeR.X) / 2;
        _gazeY.Target = (gazeL.Y + gazeR.Y) / 2;
        moving |= _gazeX.Update(dt, gazeSpring, 0.002);
        moving |= _gazeY.Update(dt, gazeSpring, 0.002);
        _lagX.Target = _gazeX.Value;
        _lagY.Target = _gazeY.Value;
        moving |= _lagX.Update(dt, 0.05 / speed);
        moving |= _lagY.Update(dt, 0.05 / speed);

        // 4. Blinking: the shapes themselves squash to a sliver and spring back.
        var blinkAllowed = !isAsleep;
        var blink = _blink.Update(_time, Settings.BlinkFrequency, blinkAllowed);
        moving |= _blink.IsBlinking;

        // 5. Dancing with the real audio energy.
        var danceTarget = Settings.DanceToMusic && input.MediaPlaying && _reaction is null && !isAsleep
            ? -input.AudioBass * 2.6
            : 0;
        _dance.Target = danceTarget;
        moving |= _dance.Update(dt, 0.045, 0.01);

        // 6. Life: slow breathing and tiny independent drifts of each eye. These run at the
        //    host's cheap idle rate and never keep the per-frame loop alive on their own.
        var breathPeriod = isAsleep ? 5.5 : 4.6;
        var breath = Math.Sin(_time * 2 * Math.PI / breathPeriod);
        var breathScale = 1 + (isAsleep ? 0.14 : 0.018) * breath;
        var breathY = (isAsleep ? 0.7 : 0.3) * breath;
        var still = isAsleep || _reaction is not null;
        _jitterL.Update(_time, dt, still);
        _jitterR.Update(_time, dt, still);

        moving |= _reaction is not null;
        moving |= input.CursorMoved;
        animating = moving;

        var gx = _gazeX.Value;
        var gy = _gazeY.Value;
        var faceTilt = gx * 3.0; // degrees: the face leans slightly towards the cursor
        var common = new Common(intent.ShakeX, intent.BounceY + _dance.Value + breathY, blink, breathScale, faceTilt);
        var left = Compose(MascotGeometry.LeftAnchor, _leftShape.Current, -1, gx, gy, _jitterL, common);
        var right = Compose(MascotGeometry.RightAnchor, _rightShape.Current, +1, _lagX.Value, _lagY.Value, _jitterR, common);
        return new MascotFrame(left, right, gx, gy);
    }

    private readonly record struct Common(double ShakeX, double OffsetY, double Blink, double BreathScale, double TiltDeg);

    private static EyeFrame Compose(Vec anchor, in EyeShape shape, int side, double gx, double gy, Jitter jitter, in Common c)
    {
        // Head-turn illusion: the eye on the side being looked at grows a touch, and the
        // eyes squeeze together slightly when looking sideways.
        var turn = 1 + 0.06 * side * gx;
        var spacing = 1 - 0.07 * Math.Abs(gx);
        var tiltY = side * MascotGeometry.EyeSpacing * Math.Tan(c.TiltDeg * Math.PI / 180);

        var x = anchor.X * spacing + shape.OffsetX + gx * MascotGeometry.GazeShiftX + c.ShakeX + jitter.X;
        var y = anchor.Y + shape.OffsetY + gy * MascotGeometry.GazeShiftY + c.OffsetY + tiltY + jitter.Y;

        var open = 1 - 0.94 * MathX.Clamp01(c.Blink);
        var heightScale = turn * c.BreathScale * jitter.Scale * open;
        var width = shape.Width * turn * (1 + 0.07 * c.Blink);
        return new EyeFrame(x, y, width,
            Math.Max(0, shape.TopHeight * heightScale),
            Math.Max(0, shape.BottomHeight * heightScale),
            shape.Rotation + c.TiltDeg);
    }

    /// <summary>Springs for the six shape parameters of one eye.</summary>
    private sealed class EyeSprings
    {
        private readonly SpringValue _w, _t, _b, _x, _y, _r;

        public EyeSprings(EyeShape initial)
        {
            _w = new(initial.Width);
            _t = new(initial.TopHeight);
            _b = new(initial.BottomHeight);
            _x = new(initial.OffsetX);
            _y = new(initial.OffsetY);
            _r = new(initial.Rotation);
        }

        public EyeShape Current => new(_w.Value, Math.Max(0, _t.Value), Math.Max(0, _b.Value), _x.Value, _y.Value, _r.Value);

        public bool Update(in EyeShape target, double dt, SpringSpec spec)
        {
            _w.Target = target.Width;
            _t.Target = target.TopHeight;
            _b.Target = target.BottomHeight;
            _x.Target = target.OffsetX;
            _y.Target = target.OffsetY;
            _r.Target = target.Rotation;
            const double eps = 0.01;
            var moving = _w.Update(dt, spec, eps);
            moving |= _t.Update(dt, spec, eps);
            moving |= _b.Update(dt, spec, eps);
            moving |= _x.Update(dt, spec, eps);
            moving |= _y.Update(dt, spec, eps);
            moving |= _r.Update(dt, spec, 0.05);
            return moving;
        }
    }

    /// <summary>Tiny, slow, random drift of one eye so the two never move in perfect lockstep.</summary>
    private sealed class Jitter
    {
        private readonly Random _random;
        private readonly SmoothValue _x = new(0), _y = new(0), _s = new(1);
        private double _nextAt;

        public Jitter(Random random) => _random = random;

        public double X => _x.Value;
        public double Y => _y.Value;
        public double Scale => _s.Value;

        public void Update(double time, double dt, bool still)
        {
            if (still)
            {
                _x.Target = 0; _y.Target = 0; _s.Target = 1;
            }
            else if (time >= _nextAt)
            {
                _x.Target = (_random.NextDouble() * 2 - 1) * 0.35;
                _y.Target = (_random.NextDouble() * 2 - 1) * 0.45;
                _s.Target = 1 + (_random.NextDouble() * 2 - 1) * 0.035;
                _nextAt = time + 1.6 + _random.NextDouble() * 2.8;
            }
            _x.Update(dt, 0.6);
            _y.Update(dt, 0.6);
            _s.Update(dt, 0.6);
        }
    }

    private void ComputeGaze(in BehaviorIntent intent, in MascotInput input, bool asleep, out Vec left, out Vec right)
    {
        if (intent.Gaze is Vec forced)
        {
            left = right = forced;
            return;
        }

        if (asleep)
        {
            left = right = new Vec(0, 0.25);
            return;
        }

        var cursorIsInteresting = input.Hovering || input.DistanceToCapsule < ProximityBehavior.NearDistance
                                  || _time - _lastCursorMove < FollowCursorGrace;
        if (Settings.FollowCursor && cursorIsInteresting)
        {
            left = LookAt(input.LeftEyeToCursor);
            right = LookAt(input.RightEyeToCursor);
            _nextWanderAt = _time + 0.8 + _random.NextDouble() * 1.5;
            return;
        }

        // Idle wandering: glance around now and then, like a living creature.
        if (_time >= _nextWanderAt)
        {
            if (Settings.FollowCursor && _random.NextDouble() < 0.35)
            {
                _wanderTarget = LookAt((input.LeftEyeToCursor + input.RightEyeToCursor) * 0.5);
            }
            else
            {
                var x = (_random.NextDouble() * 2 - 1) * 0.85;
                var y = -0.15 + _random.NextDouble() * 1.0;
                _wanderTarget = new Vec(x, y).ClampLength(1);
            }
            _nextWanderAt = _time + 1.4 + _random.NextDouble() * 3.2;
        }
        left = right = _wanderTarget;
    }

    /// <summary>Maps a cursor offset (DIP) to a normalised gaze direction with soft saturation.</summary>
    public static Vec LookAt(Vec delta)
    {
        const double kx = 140, ky = 110;
        var x = delta.X / Math.Sqrt(delta.X * delta.X + kx * kx);
        var y = delta.Y / Math.Sqrt(delta.Y * delta.Y + ky * ky);
        return new Vec(x, y).ClampLength(1);
    }
}

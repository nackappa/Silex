namespace Notchify.Core.Mascot;

/// <summary>A reaction currently playing.</summary>
public sealed record ActiveReaction(MascotReaction Kind, double StartTime, double Duration)
{
    public double Elapsed(double now) => now - StartTime;
    public bool IsOver(double now) => now - StartTime >= Duration;
}

/// <summary>Read-only view of the world handed to behaviours each frame.</summary>
public sealed class MascotContext
{
    public double Time { get; internal set; }
    public MascotInput Input { get; internal set; }
    public ActiveReaction? Reaction { get; internal set; }
    public MascotSettings Settings { get; internal set; } = new();
}

/// <summary>What a behaviour wants the mascot to do right now.</summary>
public readonly record struct BehaviorIntent(
    Expression Expression,
    Vec? Gaze = null,
    double BounceY = 0,
    double ShakeX = 0);

/// <summary>
/// Extension point of the animation system. Each frame every behaviour is asked for an
/// intent; the one with the highest priority that answers wins. New personality traits
/// are added by implementing this interface and registering it in <see cref="MascotBrain"/>.
/// </summary>
public interface IMascotBehavior
{
    string Name { get; }
    int Priority { get; }
    bool TryGetIntent(MascotContext context, out BehaviorIntent intent);
}

/// <summary>Plays one-shot reactions (music started, timer finished, poke...).</summary>
public sealed class ReactionBehavior : IMascotBehavior
{
    public string Name => "Reaction";
    public int Priority => 100;

    public static double DurationOf(MascotReaction kind) => kind switch
    {
        MascotReaction.MusicStarted => 1.6,
        MascotReaction.TrackChanged => 1.1,
        MascotReaction.TimerFinished => 2.6,
        MascotReaction.Notification => 1.5,
        MascotReaction.Wake => 0.7,
        MascotReaction.Poke => 0.9,
        _ => 1.0,
    };

    public bool TryGetIntent(MascotContext ctx, out BehaviorIntent intent)
    {
        intent = default;
        var r = ctx.Reaction;
        if (r is null || r.IsOver(ctx.Time)) return false;
        var t = r.Elapsed(ctx.Time);
        var lookAtPanel = new Vec(0, 1);

        switch (r.Kind)
        {
            case MascotReaction.MusicStarted:
                intent = new BehaviorIntent(Expression.Happy, BounceY: Hop(t, 0.0, 0.32, 3.2) + Hop(t, 0.36, 0.26, 1.6));
                return true;
            case MascotReaction.TrackChanged:
                intent = new BehaviorIntent(Expression.Curious, Gaze: t < 0.6 ? lookAtPanel : null);
                return true;
            case MascotReaction.TimerFinished:
                if (t < 0.9)
                {
                    var shake = 1.8 * Math.Sin(t * 42) * (1 - t / 0.9);
                    intent = new BehaviorIntent(Expression.Surprised, ShakeX: shake, BounceY: Hop(t, 0, 0.25, 2.4));
                }
                else
                {
                    intent = new BehaviorIntent(Expression.Attentive, Gaze: lookAtPanel);
                }
                return true;
            case MascotReaction.Notification:
                intent = new BehaviorIntent(Expression.Attentive, Gaze: lookAtPanel);
                return true;
            case MascotReaction.Wake:
                intent = new BehaviorIntent(Expression.Surprised);
                return true;
            case MascotReaction.Poke:
                intent = new BehaviorIntent(Expression.Happy, BounceY: Hop(t, 0, 0.3, 2.6));
                return true;
        }
        return false;
    }

    /// <summary>A single upward hop (negative Y is up).</summary>
    private static double Hop(double t, double start, double duration, double height)
    {
        if (t < start || t > start + duration) return 0;
        var p = (t - start) / duration;
        return -height * Math.Sin(Math.PI * p);
    }
}

/// <summary>
/// The voice assistant answers "with the eyes": while thinking the mascot looks up, curious,
/// with a slow sway; while speaking the eyes bob with the loudness of its own voice.
/// </summary>
public sealed class AssistantBehavior : IMascotBehavior
{
    public string Name => "Assistant";
    public int Priority => 95; // above sleep and proximity, below one-shot reactions

    public bool TryGetIntent(MascotContext ctx, out BehaviorIntent intent)
    {
        intent = default;
        var input = ctx.Input;
        if (input.AssistantSpeaking)
        {
            var level = Math.Clamp(input.SpeechLevel, 0, 1);
            intent = new BehaviorIntent(Expression.Happy, Gaze: new Vec(0, 0.1), BounceY: -2.8 * level);
            return true;
        }
        if (input.AssistantThinking)
        {
            // Looking up and to the side, drifting slowly from one side to the other.
            var sway = Math.Sin(ctx.Time * 2.2) * 0.35;
            intent = new BehaviorIntent(Expression.Curious, Gaze: new Vec(0.45 + sway, -0.85));
            return true;
        }
        return false;
    }
}

/// <summary>Gets drowsy and falls asleep when the computer is idle.</summary>
public sealed class SleepBehavior : IMascotBehavior
{
    public string Name => "Sleep";
    public int Priority => 80;

    public bool TryGetIntent(MascotContext ctx, out BehaviorIntent intent)
    {
        intent = default;
        var input = ctx.Input;
        if (input.MediaPlaying || input.Expanded || input.Hovering) return false;

        if (input.SystemIdleSeconds >= ctx.Settings.AsleepAfterSeconds)
        {
            intent = new BehaviorIntent(Expression.Asleep, Gaze: new Vec(0, 0.25));
            return true;
        }
        if (input.SystemIdleSeconds >= ctx.Settings.SleepyAfterSeconds)
        {
            intent = new BehaviorIntent(Expression.Sleepy);
            return true;
        }
        return false;
    }
}

/// <summary>Curious when the cursor approaches, attentive when it hovers the capsule.</summary>
public sealed class ProximityBehavior : IMascotBehavior
{
    public const double NearDistance = 150;

    public string Name => "Proximity";
    public int Priority => 60;

    public bool TryGetIntent(MascotContext ctx, out BehaviorIntent intent)
    {
        intent = default;
        var input = ctx.Input;
        if (input.Expanded) return false;
        if (input.Hovering)
        {
            intent = new BehaviorIntent(Expression.Attentive);
            return true;
        }
        if (input.DistanceToCapsule < NearDistance)
        {
            intent = new BehaviorIntent(Expression.Curious);
            return true;
        }
        return false;
    }
}

/// <summary>Opens the eyes wide for a moment when the cursor zips across the screen.</summary>
public sealed class StartleBehavior : IMascotBehavior
{
    private const double SpeedThreshold = 5000; // DIP/s
    private double _until = -1;

    public string Name => "Startle";
    public int Priority => 50;

    public bool TryGetIntent(MascotContext ctx, out BehaviorIntent intent)
    {
        intent = default;
        if (ctx.Input.CursorSpeed > SpeedThreshold && !ctx.Input.Expanded)
            _until = ctx.Time + 0.7;

        if (ctx.Time < _until)
        {
            intent = new BehaviorIntent(Expression.Surprised);
            return true;
        }
        return false;
    }
}

/// <summary>Content, half-closed eyes while music plays.</summary>
public sealed class MusicMoodBehavior : IMascotBehavior
{
    public string Name => "MusicMood";
    public int Priority => 30;

    public bool TryGetIntent(MascotContext ctx, out BehaviorIntent intent)
    {
        intent = default;
        if (!ctx.Input.MediaPlaying || ctx.Input.Expanded) return false;
        intent = new BehaviorIntent(Expression.Relaxed);
        return true;
    }
}

/// <summary>
/// Idle quirk: every so often (roughly every 15–40 s) one eye droops into a half-moon for a
/// few seconds, then opens again. Gives the calm face a bit of personality.
/// </summary>
public sealed class IdleQuirkBehavior : IMascotBehavior
{
    private readonly Random _random;
    private double _nextAt = double.NaN;
    private double _until = double.NegativeInfinity;

    public IdleQuirkBehavior(Random random) => _random = random;

    public string Name => "HalfClosed";
    public int Priority => 10;

    public bool TryGetIntent(MascotContext ctx, out BehaviorIntent intent)
    {
        intent = default;
        if (double.IsNaN(_nextAt)) _nextAt = ctx.Time + 8 + _random.NextDouble() * 14;
        if (ctx.Input.Expanded || ctx.Input.Hovering)
        {
            _until = double.NegativeInfinity;
            return false;
        }
        if (ctx.Time >= _nextAt && ctx.Time >= _until)
        {
            _until = ctx.Time + 2.5 + _random.NextDouble() * 3.5;
            _nextAt = _until + 12 + _random.NextDouble() * 24;
        }
        if (ctx.Time >= _until) return false;
        intent = new BehaviorIntent(Expression.HalfClosed);
        return true;
    }
}

/// <summary>Fallback: neutral face.</summary>
public sealed class IdleBehavior : IMascotBehavior
{
    public string Name => "Idle";
    public int Priority => 0;

    public bool TryGetIntent(MascotContext ctx, out BehaviorIntent intent)
    {
        intent = new BehaviorIntent(Expression.Neutral);
        return true;
    }
}

namespace Notchify.Core.Mascot;

/// <summary>Facial expressions the mascot can wear.</summary>
public enum Expression
{
    Neutral,
    Curious,
    Surprised,
    Sleepy,
    Asleep,
    Attentive,
    Happy,
    Relaxed,
    /// <summary>One eye stays open, the other droops into a half-moon (an occasional idle quirk).</summary>
    HalfClosed,
}

/// <summary>One-shot events the mascot reacts to.</summary>
public enum MascotReaction
{
    MusicStarted,
    TrackChanged,
    TimerFinished,
    Notification,
    Wake,
    Poke,
}

public enum BlinkFrequency
{
    Off,
    Low,
    Normal,
    High,
}

/// <summary>
/// Shape of one eye. Each eye is a plain white blob: an ellipse whose upper and lower
/// halves have independent heights, meeting on a horizontal "waist" line.
/// TopHeight = BottomHeight → round eye. TopHeight ≈ 0 → half-moon (flat top, the
/// half-closed eye of the reference). BottomHeight ≈ 0 → dome (happy "∩").
/// OffsetX/OffsetY move the waist from the eye's anchor; Rotation is in degrees (clockwise).
/// All values are DIPs at 100 % scale. There are no pupils, irises or lids by design.
/// </summary>
public readonly record struct EyeShape(
    double Width,
    double TopHeight,
    double BottomHeight,
    double OffsetX = 0,
    double OffsetY = 0,
    double Rotation = 0)
{
    public double Height => TopHeight + BottomHeight;
}

/// <summary>Both eye shapes for an expression.</summary>
public readonly record struct FacePose(EyeShape Left, EyeShape Right);

/// <summary>Layout of the mascot inside its view (shared by the brain and the renderer).</summary>
public static class MascotGeometry
{
    public const double ViewWidth = 64;
    public const double ViewHeight = 34;

    /// <summary>Half the distance between the two eye anchors.</summary>
    public const double EyeSpacing = 10.6;

    /// <summary>How far the whole face drifts towards the cursor.</summary>
    public const double GazeShiftX = 3.2;
    public const double GazeShiftY = 2.1;

    public static Vec LeftAnchor => new(-EyeSpacing, 0);
    public static Vec RightAnchor => new(EyeSpacing, 0);
}

/// <summary>
/// Expressions built only from the two white shapes. Normally both eyes are open and
/// round; now and then one droops into the half-moon of the reference (HalfClosed).
/// </summary>
public static class ExpressionLibrary
{
    public static FacePose Get(Expression expression) => expression switch
    {
        // Both open; one eye grows and lifts, the other stays a bit smaller and tilts.
        Expression.Curious => new(
            new EyeShape(12.4, 8.9, 8.7, 0, -1.2, 0),
            new EyeShape(11.0, 7.2, 7.0, 0.3, 0.4, -6)),
        // Both eyes become round.
        Expression.Surprised => new(
            new EyeShape(13.0, 9.3, 9.3, -0.4, -0.8, 0),
            new EyeShape(12.8, 8.4, 8.4, 0.4, -0.8, 0)),
        // Both flatten and droop.
        Expression.Sleepy => new(
            new EyeShape(12.4, 2.2, 4.4, 0, 1.6, 0),
            new EyeShape(13.4, 0.35, 3.6, 0, 0.6, 3)),
        // Thin slivers.
        Expression.Asleep => new(
            new EyeShape(12.6, 0.3, 1.3, 0, 2.6, 0),
            new EyeShape(13.2, 0.3, 1.2, 0, 2.2, 0)),
        // Slightly taller, closer together and raised.
        Expression.Attentive => new(
            new EyeShape(11.8, 8.9, 8.4, 0.7, -1.0, 0),
            new EyeShape(11.8, 8.9, 8.4, -0.7, -1.0, 0)),
        // Domes with flat bottoms, inner sides lifted: a smile.
        Expression.Happy => new(
            new EyeShape(12.8, 6.8, 0.45, 0, 2.6, -5),
            new EyeShape(13.4, 6.2, 0.45, 0, 2.4, 5)),
        // Resting: both half-closed half-moons.
        Expression.Relaxed => new(
            new EyeShape(12.2, 0.4, 5.6, 0, -1.6, 0),
            new EyeShape(13.4, 0.35, 5.4, 0, -1.8, 0)),
        // The reference look: round eye on the left, half-moon on the right.
        Expression.HalfClosed => new(
            new EyeShape(11.5, 8.0, 8.0, 0, 0, 0),
            new EyeShape(13.6, 0.4, 6.9, 0, -3.4, 0)),
        // Neutral: both eyes open and round (11.5 × 16).
        _ => new(
            new EyeShape(11.5, 8.0, 8.0, 0, 0, 0),
            new EyeShape(11.5, 8.0, 8.0, 0, 0, 0)),
    };
}

/// <summary>Final geometry of one eye for a frame: waist centre relative to the view centre.</summary>
public readonly record struct EyeFrame(
    double X,
    double Y,
    double Width,
    double TopHeight,
    double BottomHeight,
    double Rotation)
{
    public double Height => TopHeight + BottomHeight;

    public static EyeFrame FromShape(Vec anchor, in EyeShape s) =>
        new(anchor.X + s.OffsetX, anchor.Y + s.OffsetY, s.Width, s.TopHeight, s.BottomHeight, s.Rotation);
}

/// <summary>Output of the brain for a single frame. LookX/LookY is the face's gaze (-1..1).</summary>
public readonly record struct MascotFrame(EyeFrame Left, EyeFrame Right, double LookX, double LookY)
{
    public static readonly MascotFrame Default = new(
        EyeFrame.FromShape(MascotGeometry.LeftAnchor, ExpressionLibrary.Get(Expression.Neutral).Left),
        EyeFrame.FromShape(MascotGeometry.RightAnchor, ExpressionLibrary.Get(Expression.Neutral).Right),
        0, 0);
}

/// <summary>Per-frame environment observed by the host window.</summary>
public struct MascotInput
{
    /// <summary>Cursor position relative to each eye centre, in DIPs.</summary>
    public Vec LeftEyeToCursor;
    public Vec RightEyeToCursor;
    /// <summary>Cursor speed in DIPs per second.</summary>
    public double CursorSpeed;
    public bool CursorMoved;
    /// <summary>Distance from the cursor to the capsule edge (0 when inside).</summary>
    public double DistanceToCapsule;
    public bool Hovering;
    public bool Expanded;
    /// <summary>Seconds since the last keyboard/mouse input anywhere in the system.</summary>
    public double SystemIdleSeconds;
    public bool MediaPlaying;
    /// <summary>Low-frequency energy of the real system audio, 0..1.</summary>
    public double AudioBass;
    /// <summary>The voice assistant is working out an answer.</summary>
    public bool AssistantThinking;
    /// <summary>The voice assistant is speaking; <see cref="SpeechLevel"/> is the voice loudness 0..1.</summary>
    public bool AssistantSpeaking;
    public double SpeechLevel;
}

/// <summary>User preferences that shape the mascot's behaviour.</summary>
public sealed class MascotSettings
{
    public bool FollowCursor { get; set; } = true;
    public BlinkFrequency BlinkFrequency { get; set; } = BlinkFrequency.Normal;
    public double AnimationSpeed { get; set; } = 1.0;
    public bool DanceToMusic { get; set; } = true;
    public double SleepyAfterSeconds { get; set; } = 90;
    public double AsleepAfterSeconds { get; set; } = 240;
    public HashSet<Expression> DisabledExpressions { get; } = new();

    public bool IsEnabled(Expression e) => e switch
    {
        Expression.Neutral => true,
        // Falling asleep is part of the "sleepy" personality trait.
        Expression.Asleep => !DisabledExpressions.Contains(Expression.Sleepy) && !DisabledExpressions.Contains(Expression.Asleep),
        _ => !DisabledExpressions.Contains(e),
    };
}

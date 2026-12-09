using Notchify.Core;
using Notchify.Core.Animation;
using Notchify.Core.Mascot;

namespace Notchify.Tests;

public class MascotTests
{
    private const double Dt = 1 / 60.0;

    private static MascotInput Idle(Vec cursor) => new()
    {
        LeftEyeToCursor = cursor,
        RightEyeToCursor = cursor,
        DistanceToCapsule = 500,
        SystemIdleSeconds = 0,
    };

    private static MascotFrame Run(MascotBrain brain, double seconds, Func<double, MascotInput> input)
    {
        var frame = MascotFrame.Default;
        for (double t = 0; t < seconds; t += Dt) frame = brain.Update(Dt, input(t), out _);
        return frame;
    }

    private static readonly MascotFrame Rest = MascotFrame.Default;

    [Fact]
    public void Face_drifts_towards_cursor_to_the_right_and_down()
    {
        var brain = new MascotBrain(seed: 1);
        var frame = Run(brain, 1.0, t => Idle(new Vec(400, 300)) with { CursorMoved = true });
        Assert.True(frame.LookX > 0.5, $"LookX = {frame.LookX}");
        Assert.True(frame.LookY > 0.5, $"LookY = {frame.LookY}");
        Assert.True(frame.Left.X > Rest.Left.X + 1.5, "both eyes should move right");
        Assert.True(frame.Right.X > Rest.Right.X + 1.0);
    }

    [Fact]
    public void Face_drifts_towards_cursor_to_the_left()
    {
        var brain = new MascotBrain(seed: 2);
        var frame = Run(brain, 1.0, t => Idle(new Vec(-600, 50)) with { CursorMoved = true });
        Assert.True(frame.LookX < -0.5);
        Assert.True(frame.Right.X < Rest.Right.X - 1.0);
    }

    [Fact]
    public void Gaze_movement_is_subtle()
    {
        var brain = new MascotBrain(seed: 3);
        var frame = Run(brain, 1.5, _ => Idle(new Vec(100000, 100000)) with { CursorMoved = true });
        Assert.InRange(frame.Left.X - Rest.Left.X, 0, MascotGeometry.GazeShiftX + 1.0);
        Assert.InRange(frame.Left.Y - Rest.Left.Y, -3, MascotGeometry.GazeShiftY + 2.0);
    }

    [Fact]
    public void Follow_cursor_can_be_disabled()
    {
        var settings = new MascotSettings { FollowCursor = false };
        var brain = new MascotBrain(settings, seed: 4);
        var frame = Run(brain, 0.5, _ => Idle(new Vec(5000, 0)) with { CursorMoved = true });
        Assert.True(frame.LookX < 0.95);
    }

    [Fact]
    public void Neutral_face_has_both_eyes_open_and_round()
    {
        var face = ExpressionLibrary.Get(Expression.Neutral);
        foreach (var eye in new[] { face.Left, face.Right })
        {
            Assert.Equal(eye.TopHeight, eye.BottomHeight, 3);
            Assert.InRange(eye.Height / eye.Width, 1.1, 1.6);   // a bit taller than wide, like the reference
        }
    }

    [Fact]
    public void Half_closed_face_is_a_round_eye_and_a_half_moon()
    {
        var face = ExpressionLibrary.Get(Expression.HalfClosed);
        Assert.Equal(face.Left.TopHeight, face.Left.BottomHeight, 3);
        Assert.True(face.Right.TopHeight < 0.15 * face.Right.BottomHeight); // flat top: half-moon
    }

    [Fact]
    public void One_eye_half_closes_only_now_and_then()
    {
        var brain = new MascotBrain(seed: 40);
        double halfClosed = 0, total = 0;
        var episodes = 0;
        var was = false;
        for (double t = 0; t < 180; t += Dt)
        {
            brain.Update(Dt, Idle(new Vec(0, 200)), out _);
            var now = brain.CurrentExpression == Expression.HalfClosed;
            if (now) halfClosed += Dt;
            if (now && !was) episodes++;
            was = now;
            total += Dt;
        }
        Assert.InRange(episodes, 3, 12);                       // it happens...
        Assert.InRange(halfClosed / total, 0.04, 0.30);        // ...but the eyes are open most of the time
    }

    [Fact]
    public void Half_closed_quirk_can_be_disabled()
    {
        var settings = new MascotSettings();
        settings.DisabledExpressions.Add(Expression.HalfClosed);
        var brain = new MascotBrain(settings, seed: 41);
        for (double t = 0; t < 120; t += Dt)
        {
            brain.Update(Dt, Idle(new Vec(0, 200)), out _);
            Assert.NotEqual(Expression.HalfClosed, brain.CurrentExpression);
        }
    }

    [Fact]
    public void Surprised_makes_both_eyes_round_and_sleepy_flattens_them()
    {
        var neutral = ExpressionLibrary.Get(Expression.Neutral);
        var surprised = ExpressionLibrary.Get(Expression.Surprised);
        Assert.Equal(surprised.Right.TopHeight, surprised.Right.BottomHeight, 3);
        Assert.True(surprised.Left.Height > neutral.Left.Height);

        var sleepy = ExpressionLibrary.Get(Expression.Sleepy);
        Assert.True(sleepy.Left.Height < neutral.Left.Height * 0.5);
        Assert.True(sleepy.Right.Height < neutral.Right.Height);
        var relaxed = ExpressionLibrary.Get(Expression.Relaxed);
        Assert.True(relaxed.Left.TopHeight < 0.15 * relaxed.Left.BottomHeight, "resting: both half-closed");
    }

    [Fact]
    public void Every_expression_stays_inside_the_capsule()
    {
        foreach (Expression e in Enum.GetValues<Expression>())
        {
            var face = ExpressionLibrary.Get(e);
            foreach (var (eye, anchor) in new[] { (face.Left, MascotGeometry.LeftAnchor), (face.Right, MascotGeometry.RightAnchor) })
            {
                var maxY = Math.Abs(eye.OffsetY) + Math.Max(eye.TopHeight, eye.BottomHeight) + MascotGeometry.GazeShiftY + 3;
                var maxX = Math.Abs(anchor.X) + Math.Abs(eye.OffsetX) + eye.Width / 2 + MascotGeometry.GazeShiftX + 2;
                Assert.True(maxY < MascotGeometry.ViewHeight / 2, $"{e} too tall");
                Assert.True(maxX < MascotGeometry.ViewWidth / 2, $"{e} too wide");
            }
        }
    }

    [Fact]
    public void Expression_changes_morph_smoothly_without_jumps()
    {
        var settings = new MascotSettings { BlinkFrequency = BlinkFrequency.Off };
        var brain = new MascotBrain(settings, seed: 30);
        brain.Register(new AlwaysHalfClosed());
        var previous = Run(brain, 1.0, _ => Idle(new Vec(0, 200)));
        Assert.True(previous.Right.TopHeight < 1.5, "starts as a half-moon");
        double maxStep = 0;
        brain.React(MascotReaction.TimerFinished); // surprised: the half-moon becomes round
        for (var i = 0; i < 40; i++)
        {
            var f = brain.Update(Dt, Idle(new Vec(0, 200)), out _);
            maxStep = Math.Max(maxStep, Math.Abs(f.Right.TopHeight - previous.Right.TopHeight));
            previous = f;
        }
        Assert.True(previous.Right.TopHeight > 4, "half-moon should open up");
        Assert.True(maxStep < 1.6, $"largest per-frame change {maxStep:F2} DIP");
    }

    [Fact]
    public void LookAt_saturates_smoothly()
    {
        Assert.Equal(0, MascotBrain.LookAt(Vec.Zero).X, 6);
        Assert.InRange(MascotBrain.LookAt(new Vec(100000, 0)).X, 0.99, 1.0);
        Assert.True(MascotBrain.LookAt(new Vec(50, 0)).X < MascotBrain.LookAt(new Vec(150, 0)).X);
        Assert.True(MascotBrain.LookAt(new Vec(1000, 1000)).Length <= 1.0 + 1e-9);
    }

    [Fact]
    public void Blinks_happen_at_a_natural_rate()
    {
        var brain = new MascotBrain(seed: 5);
        double minHeight = double.MaxValue;
        for (double t = 0; t < 20; t += Dt)
        {
            var f = brain.Update(Dt, Idle(new Vec(0, 200)), out _);
            minHeight = Math.Min(minHeight, f.Left.Height);
        }
        Assert.InRange(brain.BlinkCount, 3, 12);
        Assert.True(minHeight < 1.5, $"the round eye should squash to a sliver during a blink ({minHeight:F2})");
    }

    [Fact]
    public void Blinking_can_be_turned_off()
    {
        var brain = new MascotBrain(new MascotSettings { BlinkFrequency = BlinkFrequency.Off }, seed: 6);
        Run(brain, 20, _ => Idle(new Vec(0, 200)));
        Assert.Equal(0, brain.BlinkCount);
    }

    [Fact]
    public void High_blink_frequency_blinks_more_than_low()
    {
        var low = new MascotBrain(new MascotSettings { BlinkFrequency = BlinkFrequency.Low }, seed: 7);
        var high = new MascotBrain(new MascotSettings { BlinkFrequency = BlinkFrequency.High }, seed: 7);
        Run(low, 60, _ => Idle(new Vec(0, 200)));
        Run(high, 60, _ => Idle(new Vec(0, 200)));
        Assert.True(high.BlinkCount > low.BlinkCount);
    }

    [Fact]
    public void Approaching_cursor_makes_it_curious_and_hover_makes_it_attentive()
    {
        var brain = new MascotBrain(seed: 8);
        brain.Update(Dt, Idle(new Vec(0, 80)) with { DistanceToCapsule = 80, CursorMoved = true }, out _);
        Assert.Equal(Expression.Curious, brain.CurrentExpression);
        brain.Update(Dt, Idle(new Vec(0, 5)) with { DistanceToCapsule = 0, Hovering = true }, out _);
        Assert.Equal(Expression.Attentive, brain.CurrentExpression);
    }

    [Fact]
    public void Timer_finished_reaction_is_surprised_then_attentive_then_ends()
    {
        var brain = new MascotBrain(seed: 9);
        brain.React(MascotReaction.TimerFinished);
        brain.Update(Dt, Idle(new Vec(0, 200)), out var animating);
        Assert.Equal(Expression.Surprised, brain.CurrentExpression);
        Assert.True(animating);
        Run(brain, 1.2, _ => Idle(new Vec(0, 200)));
        Assert.Equal(Expression.Attentive, brain.CurrentExpression);
        Run(brain, 2.0, _ => Idle(new Vec(0, 200)));
        Assert.Equal(Expression.Neutral, brain.CurrentExpression);
    }

    [Fact]
    public void Music_start_makes_it_happy_then_relaxed_while_playing()
    {
        var brain = new MascotBrain(seed: 10);
        brain.React(MascotReaction.MusicStarted);
        brain.Update(Dt, Idle(new Vec(0, 200)) with { MediaPlaying = true }, out _);
        Assert.Equal(Expression.Happy, brain.CurrentExpression);
        Run(brain, 2.0, _ => Idle(new Vec(0, 200)) with { MediaPlaying = true });
        Assert.Equal(Expression.Relaxed, brain.CurrentExpression);
    }

    [Fact]
    public void Falls_asleep_when_idle_and_wakes_up_surprised()
    {
        var brain = new MascotBrain(seed: 11);
        var frame = Run(brain, 3, _ => Idle(new Vec(0, 200)) with { SystemIdleSeconds = 600 });
        Assert.Equal(Expression.Asleep, brain.CurrentExpression);
        Assert.True(frame.Left.Height < 3.5, $"asleep eyes are thin slivers ({frame.Left.Height:F2})");

        brain.Update(Dt, Idle(new Vec(0, 200)) with { SystemIdleSeconds = 0, CursorMoved = true }, out _);
        brain.Update(Dt, Idle(new Vec(0, 200)) with { SystemIdleSeconds = 0, CursorMoved = true }, out _);
        Assert.Equal(Expression.Surprised, brain.CurrentExpression);
    }

    [Fact]
    public void Sleepy_before_asleep()
    {
        var brain = new MascotBrain(seed: 12);
        brain.Update(Dt, Idle(new Vec(0, 200)) with { SystemIdleSeconds = 120 }, out _);
        Assert.Equal(Expression.Sleepy, brain.CurrentExpression);
    }

    [Fact]
    public void Disabled_expression_falls_back_to_neutral()
    {
        var settings = new MascotSettings();
        settings.DisabledExpressions.Add(Expression.Curious);
        var brain = new MascotBrain(settings, seed: 13);
        brain.Update(Dt, Idle(new Vec(0, 80)) with { DistanceToCapsule = 80 }, out _);
        Assert.Equal(Expression.Neutral, brain.CurrentExpression);
    }

    [Fact]
    public void Disabling_sleepy_also_prevents_sleeping()
    {
        var settings = new MascotSettings();
        settings.DisabledExpressions.Add(Expression.Sleepy);
        var brain = new MascotBrain(settings, seed: 14);
        brain.Update(Dt, Idle(new Vec(0, 200)) with { SystemIdleSeconds = 999 }, out _);
        Assert.Equal(Expression.Neutral, brain.CurrentExpression);
    }

    [Fact]
    public void Dances_with_real_bass_energy_only_when_enabled()
    {
        var brain = new MascotBrain(seed: 15);
        var dancing = Run(brain, 2.0, _ => Idle(new Vec(0, 200)) with { MediaPlaying = true, AudioBass = 1 });

        var still = new MascotBrain(new MascotSettings { DanceToMusic = false }, seed: 15);
        var calm = Run(still, 2.0, _ => Idle(new Vec(0, 200)) with { MediaPlaying = true, AudioBass = 1 });
        Assert.True(dancing.Left.Y < calm.Left.Y - 1.5, $"{dancing.Left.Y} vs {calm.Left.Y}");

        var silent = new MascotBrain(seed: 15);
        var quiet = Run(silent, 2.0, _ => Idle(new Vec(0, 200)) with { MediaPlaying = true, AudioBass = 0 });
        Assert.Equal(calm.Left.Y, quiet.Left.Y, 3);
    }

    [Fact]
    public void Thinking_assistant_looks_up_curious()
    {
        var brain = new MascotBrain(seed: 50);
        var frame = Run(brain, 1.0, _ => Idle(new Vec(0, 200)) with { AssistantThinking = true });
        Assert.Equal(Expression.Curious, brain.CurrentExpression);
        Assert.True(frame.LookY < -0.4, $"looks up ({frame.LookY:F2})");
    }

    [Fact]
    public void Speaking_assistant_bobs_with_its_voice_even_when_idle_for_long()
    {
        var quiet = new MascotBrain(seed: 51);
        var loud = new MascotBrain(seed: 51);
        var a = Run(quiet, 1.0, _ => Idle(new Vec(0, 200)) with { AssistantSpeaking = true, SpeechLevel = 0, SystemIdleSeconds = 999 });
        var b = Run(loud, 1.0, _ => Idle(new Vec(0, 200)) with { AssistantSpeaking = true, SpeechLevel = 1, SystemIdleSeconds = 999 });
        Assert.Equal(Expression.Happy, loud.CurrentExpression);   // not asleep while talking
        Assert.True(b.Left.Y < a.Left.Y - 2, $"{b.Left.Y:F2} vs {a.Left.Y:F2}");
    }

    [Fact]
    public void Custom_behaviors_can_be_registered()
    {
        var brain = new MascotBrain(seed: 16);
        brain.Register(new AlwaysHappy());
        brain.Update(Dt, Idle(new Vec(0, 200)), out _);
        Assert.Equal(Expression.Happy, brain.CurrentExpression);
        Assert.Equal("AlwaysHappy", brain.ActiveBehavior);
    }

    private sealed class AlwaysHalfClosed : IMascotBehavior
    {
        public string Name => "AlwaysHalfClosed";
        public int Priority => 90; // below reactions, so the surprise still wins

        public bool TryGetIntent(MascotContext context, out BehaviorIntent intent)
        {
            intent = new BehaviorIntent(Expression.HalfClosed);
            return true;
        }
    }

    private sealed class AlwaysHappy : IMascotBehavior
    {
        public string Name => "AlwaysHappy";
        public int Priority => 200;

        public bool TryGetIntent(MascotContext context, out BehaviorIntent intent)
        {
            intent = new BehaviorIntent(Expression.Happy);
            return true;
        }
    }
}

public class SpringTests
{
    [Fact]
    public void SmoothValue_reaches_target_without_overshoot()
    {
        var v = new SmoothValue(0) { Target = 1 };
        double max = 0;
        for (var i = 0; i < 120; i++)
        {
            v.Update(1 / 60.0, 0.15);
            max = Math.Max(max, v.Value);
        }
        Assert.Equal(1, v.Value, 3);
        Assert.True(max <= 1.0001);
        Assert.True(v.IsSettled());
    }

    [Fact]
    public void SpringValue_overshoots_a_little_when_underdamped_and_settles()
    {
        var v = new SpringValue(124) { Target = 640 };
        double max = 0;
        var frames = 0;
        while (v.Update(1 / 60.0, 3.3, 0.72) && frames++ < 600) max = Math.Max(max, v.Value);
        Assert.True(max > 640, "expected slight elastic overshoot");
        Assert.True(max < 700, "overshoot should stay subtle");
        Assert.Equal(640, v.Value, 3);
        Assert.True(frames < 300);
    }

    [Fact]
    public void Spring_is_stable_with_large_time_steps()
    {
        var v = new SpringValue(0) { Target = 100 };
        for (var i = 0; i < 50; i++) v.Update(0.1, 4, 0.9);
        Assert.Equal(100, v.Value, 2);
    }
}

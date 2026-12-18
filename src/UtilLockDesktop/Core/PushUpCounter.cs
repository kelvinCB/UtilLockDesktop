namespace UtilLock.Desktop.Core;

/// <summary>A body landmark in image pixels plus the detector's confidence (0..1).</summary>
public readonly record struct Landmark(float X, float Y, float Confidence);

/// <summary>
/// What the camera needs to see for a front-facing push-up: both shoulders. The camera sits on the
/// floor in front of the person, so hips, elbows and ankles are usually out of frame; the hands are
/// only used to give advice and to notice that the camera moved.
/// </summary>
public sealed record FrontPose(Landmark LeftShoulder, Landmark RightShoulder, bool HandsInView);

public enum PushUpPhase
{
    /// <summary>The shoulders are not clearly visible.</summary>
    ShowShoulders,

    /// <summary>Shoulders visible: hold still in the starting position so the top level can be learned.</summary>
    Calibrating,

    /// <summary>Arms extended at the top, waiting for the next repetition.</summary>
    Ready,

    /// <summary>Lowering towards the floor.</summary>
    GoingDown,

    /// <summary>At the bottom: push back up.</summary>
    PushUp,

    Done,
}

/// <summary><see cref="Depth"/> is 0 at the top and 1 at the depth needed to count; null when unknown.</summary>
public sealed record PushUpState(int Count, int Target, PushUpPhase Phase, float? Depth, bool HandsInView)
{
    public bool Done => Count >= Target;
}

/// <summary>
/// Counts push-ups with the camera in front of the person. Same rules and numbers as the Android app.
/// <para>
/// The signal is the height of the shoulders in the image divided by the distance between them.
/// Dividing by the shoulder width cancels how far the camera is, so no calibration of distance is
/// needed. After the person holds still at the top for a moment, a repetition is counted when the
/// shoulders go down by at least <c>depthToCount</c> shoulder widths and come back up.
/// </para>
/// </summary>
public sealed class PushUpCounter(
    int target = 5,
    float minConfidence = 0.5f,
    long handsGraceMs = 600,
    float minShoulderWidthPx = 40f,
    int calibrationFrames = 6,
    float calibrationJitter = 0.15f,
    float downStart = 0.12f,
    float depthToCount = 0.35f,
    float upThreshold = 0.10f,
    float widthChangeToRecalibrate = 0.45f,
    long dropoutToleranceMs = 800,
    long minRepDurationMs = 500,
    float smoothing = 0.5f)
{
    private enum Stage { Calibrating, Up, Down }

    private const long Never = long.MinValue / 2;

    private Stage _stage = Stage.Calibrating;
    private float? _smoothedLevel;
    private float _top, _bottom, _referenceWidth;
    private readonly Queue<float> _calibration = new();
    private long _lastSeenAt = Never, _lastRepAt = Never;
    private long? _handsLostAt;
    private int _count;
    private bool _handsInView;

    public int Target => target;

    /// <summary>The camera itself moved: shoulder heights are meaningless, so learn the top level again.</summary>
    public void CameraMoved() => Recalibrate();

    public PushUpState OnPose(FrontPose? pose, long nowMs)
    {
        if (_count >= target) return State(PushUpPhase.Done, null);

        if (pose is null || pose.LeftShoulder.Confidence < minConfidence || pose.RightShoulder.Confidence < minConfidence)
        {
            if (nowMs - _lastSeenAt > dropoutToleranceMs) Recalibrate();
            return State(PushUpPhase.ShowShoulders, null);
        }
        _lastSeenAt = nowMs;
        _handsInView = pose.HandsInView;

        if (!pose.HandsInView)
        {
            // Nothing counts while the hands are out of view; after a short grace the top level is forgotten.
            _handsLostAt ??= nowMs;
            if (nowMs - _handsLostAt > handsGraceMs) Recalibrate();
            return State(PushUpPhase.Calibrating, null);
        }
        _handsLostAt = null;

        var width = Width(pose);
        if (width < minShoulderWidthPx)
        {
            Recalibrate();
            return State(PushUpPhase.ShowShoulders, null);
        }
        // The person moved closer or further away: the old top level no longer applies.
        if (_referenceWidth > 0f && MathF.Abs(width / _referenceWidth - 1f) > widthChangeToRecalibrate) Recalibrate();

        var raw = (pose.LeftShoulder.Y + pose.RightShoulder.Y) / 2f / width;
        var level = _smoothedLevel is { } previous ? previous + smoothing * (raw - previous) : raw;
        _smoothedLevel = level;

        switch (_stage)
        {
            case Stage.Calibrating:
                _calibration.Enqueue(level);
                if (_calibration.Count > calibrationFrames) _calibration.Dequeue();
                if (_calibration.Count == calibrationFrames && _calibration.Max() - _calibration.Min() <= calibrationJitter)
                {
                    _top = _calibration.Average();
                    _referenceWidth = width;
                    _stage = Stage.Up;
                }
                break;
            case Stage.Up:
                // Near the top: follow slow drift so the baseline stays accurate.
                if (level < _top + downStart) _top += 0.1f * (level - _top);
                else
                {
                    _stage = Stage.Down;
                    _bottom = level;
                }
                break;
            case Stage.Down:
                _bottom = MathF.Max(_bottom, level);
                if (level <= _top + upThreshold)
                {
                    _stage = Stage.Up;
                    if (_bottom - _top >= depthToCount && nowMs - _lastRepAt >= minRepDurationMs)
                    {
                        _count++;
                        _lastRepAt = nowMs;
                        if (_count >= target) return State(PushUpPhase.Done, 0f);
                    }
                }
                break;
        }

        float? depth = _stage == Stage.Calibrating ? null : MathF.Max(0f, (level - _top) / depthToCount);
        var phase = _stage switch
        {
            Stage.Calibrating => PushUpPhase.Calibrating,
            Stage.Down => _bottom - _top >= depthToCount ? PushUpPhase.PushUp : PushUpPhase.GoingDown,
            _ => PushUpPhase.Ready,
        };
        return State(phase, depth);
    }

    public static float Width(FrontPose pose) => float.Hypot(
        pose.LeftShoulder.X - pose.RightShoulder.X, pose.LeftShoulder.Y - pose.RightShoulder.Y);

    private void Recalibrate()
    {
        _stage = Stage.Calibrating;
        _smoothedLevel = null;
        _referenceWidth = 0f;
        _handsLostAt = null;
        _calibration.Clear();
    }

    private PushUpState State(PushUpPhase phase, float? depth) => new(_count, target, phase, depth, _handsInView);
}

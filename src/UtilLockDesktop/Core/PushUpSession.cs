namespace UtilLock.Desktop.Core;

/// <summary>Getting out of the protection on Windows costs much more than silencing the alarm.</summary>
public static class StopRules
{
    /// <summary>Push-ups to switch the protection off, quit, or remove a word or a site.</summary>
    public const int Reps = 100;

    /// <summary>
    /// On, as on the phone. The counter screen keeps a "solo pruebas" button that skips them, so a
    /// broken camera does not lock anyone in while the app is being tried out.
    /// </summary>
    public static readonly bool Enforced = true;

    /// <summary>What it costs: 0 if the rule is ever switched off.</summary>
    public static int Required => Enforced ? Reps : 0;
}

/// <summary>
/// One visit to the counter screen: the get-ready countdown, the count itself and whether the alarm
/// should be making noise. Times are milliseconds from any steady clock.
/// </summary>
public sealed class PushUpSession(int target, long startedAtMs)
{
    public const int CountdownSeconds = 3;

    /// <summary>The alarm sounds after this long without seeing a person.</summary>
    public const long AbsenceGraceMs = 1500;

    /// <summary>How far both hands may move, in shoulder widths, before the camera is taken to have moved.</summary>
    private const float HandShift = 0.3f;

    private readonly PushUpCounter _counter = new(target);
    private long? _readyAt;
    private long _lastSeenAt = startedAtMs;
    private int _seenInARow;
    private (float Left, float Right)? _hands;

    public PushUpState State { get; private set; } = new(0, target, PushUpPhase.ShowShoulders, null, false);

    /// <summary>The camera delivers pictures: the countdown starts, once.</summary>
    public void CameraReady(long nowMs) => _readyAt ??= nowMs;

    /// <summary>Seconds left to get into position; 0 when counting, null while there is no camera yet.</summary>
    public int? Countdown(long nowMs) => _readyAt is { } at
        ? (int)Math.Max(0, Math.Ceiling(CountdownSeconds - (nowMs - at) / 1000.0))
        : null;

    public bool AlarmShouldSound(long nowMs) => !State.Done && nowMs - _lastSeenAt >= AbsenceGraceMs;

    public PushUpState OnFrame(PoseFrame frame, long nowMs)
    {
        if (State.Done) return State;

        // Two frames in a row, so that a single false detection does not silence the alarm.
        _seenInARow = frame.Person ? _seenInARow + 1 : 0;
        if (_seenInARow >= 2) _lastSeenAt = nowMs;

        if (Countdown(nowMs) != 0) return State;

        if (CameraMoved(frame)) _counter.CameraMoved();
        State = _counter.OnPose(frame.Front, nowMs);
        // Where the hands rest at the top, to compare with while going down.
        if (State.Phase is PushUpPhase.Calibrating or PushUpPhase.ShowShoulders)
            _hands = frame.Front is { HandsInView: true } ? (frame.LeftWrist.Y, frame.RightWrist.Y) : null;
        return State;
    }

    /// <summary>
    /// In a push-up the hands stay on the floor while the shoulders go down. When the camera is
    /// tilted or lifted the hands slide together with the shoulders, and that must not count. (The
    /// phone app uses the phone's gravity sensor for this; a connected camera only gives pictures.)
    /// </summary>
    private bool CameraMoved(PoseFrame frame)
    {
        if (_hands is not { } rest || frame.Front is not { HandsInView: true } front) return false;
        var limit = HandShift * PushUpCounter.Width(front);
        float left = frame.LeftWrist.Y - rest.Left, right = frame.RightWrist.Y - rest.Right;
        if (MathF.Abs(left) <= limit || MathF.Abs(right) <= limit || MathF.Sign(left) != MathF.Sign(right)) return false;
        _hands = null;
        return true;
    }

    // ---- what the screen says ----

    public static string Title(PushUpState state) => state.Phase switch
    {
        PushUpPhase.ShowShoulders => "Muéstrame tus hombros",
        PushUpPhase.Done => "¡Listo!",
        _ when !state.HandsInView => "Mantén las manos a la vista",
        PushUpPhase.Calibrating => "Quédate quieto arriba",
        PushUpPhase.Ready => "Baja",
        PushUpPhase.GoingDown => "Sigue bajando",
        _ => "¡Sube!",
    };

    public static string Hint(PushUpState state) => state.Phase switch
    {
        PushUpPhase.ShowShoulders => "Ponte frente a la cámara, con la cabeza y los hombros dentro de la imagen.",
        PushUpPhase.Done => "",
        _ when !state.HandsInView => "Pon las manos dentro del encuadre de la cámara.",
        PushUpPhase.Calibrating => "Con los brazos estirados, un segundo.",
        _ => "",
    };
}

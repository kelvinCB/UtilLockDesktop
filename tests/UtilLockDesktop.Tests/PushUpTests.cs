using System.Text.Json;
using UtilLock.Desktop.Core;

/// <summary>The push-up counter (same cases as on Android) and the rules around it.</summary>
internal static class PushUpTests
{
    /// <summary>Both shoulders <paramref name="width"/> px apart at height y; larger y is lower in the image.</summary>
    private static FrontPose Pose(float y, float width = 200f, float confidence = 0.9f, bool hands = true) =>
        new(new Landmark(100f, y, confidence), new Landmark(100f + width, y, confidence), hands);

    private static long Hold(PushUpCounter counter, long start = 0)
    {
        for (var i = 0; i < 8; i++, start += 150) counter.OnPose(Pose(400f), start);
        return start;
    }

    private static long Play(PushUpCounter counter, long t, long step, float width, bool hands, params float[] heights)
    {
        foreach (var y in heights)
        {
            counter.OnPose(Pose(y, width, hands: hands), t);
            t += step;
        }
        return t;
    }

    /// <summary>One full repetition: down about 0.5 shoulder widths and back up.</summary>
    private static long Rep(PushUpCounter counter, long t, long step = 150) =>
        Play(counter, t, step, 200f, true, 400, 430, 480, 500, 500, 480, 430, 400, 400, 400, 400);

    public static void Run(Action<bool, string> check)
    {
        Counter(check);
        Frames(check);
        Session(check);
    }

    private static void Counter(Action<bool, string> check)
    {
        check(new PushUpCounter().OnPose(null, 0).Phase == PushUpPhase.ShowShoulders, "sin persona pide los hombros");
        check(new PushUpCounter().OnPose(Pose(400, confidence: 0.2f), 0).Phase == PushUpPhase.ShowShoulders,
            "hombros dudosos no valen");

        var c = new PushUpCounter();
        check(c.OnPose(Pose(400), 0).Phase == PushUpPhase.Calibrating, "primero calibra");
        Hold(c, 150);
        check(c.OnPose(Pose(400), 5000).Phase == PushUpPhase.Ready, "quieto arriba queda listo");

        c = new PushUpCounter();
        var state = c.OnPose(Pose(400), 0);
        for (var i = 0; i < 8; i++) state = c.OnPose(Pose(i % 2 == 0 ? 500 + i * 10 : 400), 150 * (i + 1));
        check(state.Phase == PushUpPhase.Calibrating, "moviéndose sigue calibrando");

        c = new PushUpCounter();
        var t = Rep(c, Hold(c));
        check(c.OnPose(Pose(400), t).Count == 1, "una flexión completa cuenta una");

        c = new PushUpCounter();
        t = Hold(c);
        var deepest = 0f;
        foreach (var y in new[] { 430f, 480f, 500f, 500f }) deepest = MathF.Max(deepest, c.OnPose(Pose(y), t += 150).Depth ?? 0);
        check(deepest >= 1f, "la barra llega al fondo");

        c = new PushUpCounter();
        t = Play(c, Hold(c), 150, 200, true, 440, 450, 450, 440, 400, 400, 400, 400);
        check(c.OnPose(Pose(400), t).Count == 0, "media flexión no cuenta");

        c = new PushUpCounter();
        t = Play(c, Hold(c), 150, 200, true, 405, 415, 405, 400, 410, 400);
        check(c.OnPose(Pose(400), t).Count == 0, "un temblor no cuenta");

        c = new PushUpCounter(target: 3);
        t = Hold(c);
        for (var i = 0; i < 3; i++) t = Rep(c, t) + 700;
        state = c.OnPose(Pose(400), t);
        check(state is { Done: true, Count: 3, Phase: PushUpPhase.Done }, "termina al llegar a la meta");

        c = new PushUpCounter(minRepDurationMs: 2000);
        t = Rep(c, Rep(c, Hold(c)), step: 40);
        check(c.OnPose(Pose(400), t).Count == 1, "demasiado rápido no cuenta");

        c = new PushUpCounter();
        Hold(c);
        check(c.OnPose(Pose(700, width: 400), 5000).Phase == PushUpPhase.Calibrating, "acercarse vuelve a calibrar");

        c = new PushUpCounter();
        t = Hold(c);
        c.OnPose(null, t + 2000);
        check(c.OnPose(Pose(400), t + 2150).Phase == PushUpPhase.Calibrating, "perderte de vista vuelve a calibrar");

        c = new PushUpCounter();
        t = Hold(c);
        c.OnPose(null, t + 200);
        check(c.OnPose(Pose(400), t + 350).Phase == PushUpPhase.Ready, "un parpadeo mantiene la calibración");

        c = new PushUpCounter();
        check(!c.OnPose(Pose(400, hands: false), 0).HandsInView && c.OnPose(Pose(400), 150).HandsInView,
            "dice si ve las manos");

        c = new PushUpCounter();
        t = Play(c, Hold(c), 150, 200, false, 400, 430, 480, 500, 500, 480, 430, 400, 400, 400, 400);
        check(c.OnPose(Pose(400, hands: false), t).Count == 0, "sin manos a la vista no cuenta");

        c = new PushUpCounter();
        t = Hold(c);
        c.CameraMoved();
        check(c.OnPose(Pose(400), t).Phase == PushUpPhase.Calibrating, "si la cámara se mueve se olvida la altura");
        t = Play(c, t, 150, 200, true, 480, 500, 500, 400);
        check(c.OnPose(Pose(400), t).Count == 0, "y ese movimiento no cuenta");

        c = new PushUpCounter();
        t = 0;
        for (var i = 0; i < 8; i++, t += 150) c.OnPose(Pose(200, width: 100), t);
        t = Play(c, t, 150, 100, true, 200, 215, 240, 250, 250, 240, 215, 200, 200, 200, 200);
        check(c.OnPose(Pose(200, width: 100), t).Count == 1, "da igual lo lejos que esté la cámara");
    }

    /// <summary>The 33 points of a person facing the camera, as fractions of the image.</summary>
    internal static float[] Body(float shoulders, float wrists = 0.9f, float visibility = 0.9f)
    {
        var values = new float[PoseFrame.Points * 3];
        for (var i = 0; i < PoseFrame.Points; i++)
            (values[i * 3], values[i * 3 + 1], values[i * 3 + 2]) = (0.5f, shoulders - 0.1f, i <= 16 ? visibility : 0.05f);
        void Put(int point, float x, float y) => (values[point * 3], values[point * 3 + 1]) = (x, y);
        Put(PoseFrame.LeftShoulder, 0.65f, shoulders);
        Put(PoseFrame.RightShoulder, 0.35f, shoulders);
        Put(PoseFrame.LeftWristPoint, 0.75f, wrists);
        Put(PoseFrame.RightWristPoint, 0.25f, wrists);
        return values;
    }

    private static void Frames(Action<bool, string> check)
    {
        var frame = PoseFrame.From(Body(0.5f), 1280, 720);
        check(frame is { Person: true, Front.HandsInView: true }, "lee hombros y manos");
        check(Math.Abs(PushUpCounter.Width(frame.Front!) - 256) < 0.5f, "mide en píxeles de una imagen de 480 de alto");
        check(PoseFrame.From(Body(0.5f, wrists: 1.1f), 1280, 720).Front is { HandsInView: false }, "manos fuera de la imagen");
        check(PoseFrame.From(Body(1.05f), 1280, 720).Front is null, "hombros fuera de la imagen no valen");
        check(!PoseFrame.From(Body(0.5f, visibility: 0.2f), 1280, 720).Person, "puntos dudosos no son una persona");
        check(PoseFrame.From([], 1280, 720) == PoseFrame.Empty, "sin puntos no hay nadie");

        using var message = JsonDocument.Parse(
            $$"""{"type":"frame","w":640,"h":480,"points":{{JsonSerializer.Serialize(Body(0.5f))}}}""");
        check(PoseFrame.Parse(message.RootElement) is { Person: true }, "lee el mensaje de la página");
        using var broken = JsonDocument.Parse("""{"type":"frame","w":640,"h":480,"points":["x"]}""");
        check(PoseFrame.Parse(broken.RootElement) is null, "ignora un mensaje roto");
    }

    private static PoseFrame Seen(float shoulders, float wrists = 0.9f) =>
        PoseFrame.From(Body(shoulders, wrists), 1280, 720);

    /// <summary>Holds still at the top until counting starts; returns the time after.</summary>
    private static long Ready(PushUpSession session, float wrists = 0.9f)
    {
        session.CameraReady(0);
        var t = 0L;
        for (; t < 4000; t += 100) session.OnFrame(Seen(0.45f, wrists), t);
        return t;
    }

    private static void Session(Action<bool, string> check)
    {
        var s = new PushUpSession(5, 0);
        check(!s.AlarmShouldSound(1400) && s.AlarmShouldSound(1500), "sin nadie 1,5 s suena");
        check(s.Countdown(2000) is null, "sin cámara no hay cuenta atrás");
        s.OnFrame(Seen(0.45f), 2000);
        check(s.AlarmShouldSound(2000), "un solo fotograma no la calla");
        s.OnFrame(Seen(0.45f), 2100);
        check(!s.AlarmShouldSound(2100), "con persona a la vista se calla");
        check(s.AlarmShouldSound(3600), "si la persona se va vuelve a sonar");

        s = new PushUpSession(5, 0);
        s.CameraReady(1000);
        check(s.Countdown(1000) == 3 && s.Countdown(2500) == 2 && s.Countdown(4000) == 0, "cuenta atrás de 3 s");
        var t = 1000L;
        for (var i = 0; i < 20; i++, t += 100) s.OnFrame(Seen(0.45f), t);
        check(s.State.Phase == PushUpPhase.ShowShoulders, "durante la cuenta atrás no cuenta nada");

        // A real push-up: the shoulders go down, the hands stay where they are.
        float[] down = [0.45f, 0.52f, 0.62f, 0.68f, 0.68f, 0.68f, 0.62f, 0.52f, 0.45f, 0.45f, 0.45f, 0.45f, 0.45f];
        s = new PushUpSession(2, 0);
        t = Ready(s);
        foreach (var y in down) s.OnFrame(Seen(y), t += 100);
        check(s.State.Count == 1, "flexión con las manos quietas cuenta");
        t += 600;
        foreach (var y in down) s.OnFrame(Seen(y), t += 100);
        check(s.State is { Done: true, Count: 2 }, "al llegar a la meta termina");
        check(!s.AlarmShouldSound(t + 60_000), "terminado ya no suena");

        // Tilting the camera: shoulders and hands slide together.
        s = new PushUpSession(5, 0);
        t = Ready(s, wrists: 0.7f);
        foreach (var y in down) s.OnFrame(Seen(y, wrists: 0.7f + (y - 0.45f)), t += 100);
        check(s.State.Count == 0, "mover la cámara no cuenta");

        check(StopRules.Reps == 100 && AlarmRules.Reps == 5, "5 para la alarma, 100 para salir");
        check(StopRules.Enforced && StopRules.Required == 100, "desactivar cuesta las 100");
    }
}

using System.Text.Json;

namespace UtilLock.Desktop.Core;

/// <summary>
/// What one analyzed camera frame says: is a person there, and where are the shoulders and wrists.
/// The camera page only sends these numbers, never a picture.
/// </summary>
public sealed record PoseFrame(bool Person, FrontPose? Front, Landmark LeftWrist, Landmark RightWrist)
{
    public static readonly PoseFrame Empty = new(false, null, default, default);

    // Positions in MediaPipe's list of 33 body points.
    public const int Points = 33, LeftShoulder = 11, RightShoulder = 12, LeftWristPoint = 15, RightWristPoint = 16;

    private const float Seen = 0.5f;
    private const int PointsForAPerson = 8;

    /// <summary>The counter's thresholds were tuned on images whose short side is this many pixels.</summary>
    private const float ShortSide = 480f;

    /// <param name="values">x, y (both 0..1 of the image) and visibility for each of the 33 points.</param>
    public static PoseFrame From(IReadOnlyList<float> values, int width, int height)
    {
        if (values.Count != Points * 3 || width <= 0 || height <= 0) return Empty;
        var scale = ShortSide / Math.Min(width, height);
        Landmark Point(int i) => new(values[i * 3] * width * scale, values[i * 3 + 1] * height * scale, values[i * 3 + 2]);
        bool Inside(int i) => values[i * 3] is >= 0f and <= 1f && values[i * 3 + 1] is >= 0f and <= 1f;

        var person = Enumerable.Range(0, Points).Count(i => values[i * 3 + 2] >= Seen) >= PointsForAPerson;
        var hands = new[] { LeftWristPoint, RightWristPoint }.All(i => values[i * 3 + 2] >= Seen && Inside(i));
        // Both shoulders must really be inside the image: the detector also "guesses" joints that are out of frame.
        var front = Inside(LeftShoulder) && Inside(RightShoulder)
            ? new FrontPose(Point(LeftShoulder), Point(RightShoulder), hands)
            : null;
        return new PoseFrame(person, front, Point(LeftWristPoint), Point(RightWristPoint));
    }

    /// <summary>Reads a "frame" message of the camera page: {"type":"frame","w":1280,"h":720,"points":[…]}.</summary>
    public static PoseFrame? Parse(JsonElement message)
    {
        if (message.ValueKind != JsonValueKind.Object
            || !message.TryGetProperty("w", out var w) || !w.TryGetInt32(out var width)
            || !message.TryGetProperty("h", out var h) || !h.TryGetInt32(out var height)
            || !message.TryGetProperty("points", out var points) || points.ValueKind != JsonValueKind.Array)
            return null;
        var values = new List<float>(Points * 3);
        foreach (var item in points.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetSingle(out var value)) return null;
            values.Add(value);
        }
        return From(values, width, height);
    }
}

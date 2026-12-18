using System.Media;
using System.Windows.Threading;
using UtilLock.Desktop.Core;

namespace UtilLock.Desktop.Platform;

/// <summary>
/// The loud looping alarm. While it sounds it keeps the output up (lower on headphones, to spare the
/// ears); disposing it stops the noise and puts every volume it touched back.
/// </summary>
internal sealed class PushUpAlarm : IDisposable
{
    private const float SpeakerLevel = 1f, HeadphoneLevel = 0.5f;

    private readonly SoundPlayer _player = new(new MemoryStream(AlarmRules.Wav()));
    private readonly DispatcherTimer _check = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly Dictionary<string, (float Level, bool Muted)> _before = [];
    private bool _disposed;

    public PushUpAlarm()
    {
        _check.Tick += (_, _) => TurnUp();
        TurnUp();
        _check.Start();
        _player.PlayLooping();
    }

    private void TurnUp()
    {
        if (Volume.Default() is not { } volume) return;
        _before.TryAdd(volume.Id, (volume.Level, volume.Muted));
        var target = volume.IsHeadphones ? HeadphoneLevel : SpeakerLevel;
        if (volume.Muted) volume.Muted = false;
        if (Math.Abs(volume.Level - target) > 0.005f) volume.Level = target;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _check.Stop();
        _player.Stop();
        _player.Dispose();
        // Only the current output can be restored through this handle, which is the usual case.
        if (Volume.Default() is { } volume && _before.TryGetValue(volume.Id, out var before))
        {
            volume.Level = before.Level;
            volume.Muted = before.Muted;
        }
    }
}

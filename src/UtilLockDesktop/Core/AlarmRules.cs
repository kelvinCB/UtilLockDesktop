namespace UtilLock.Desktop.Core;

/// <summary>When a block rings the push-up alarm, and what it sounds like.</summary>
public static class AlarmRules
{
    public const int Reps = 5;
    public const int SampleRate = 44100;

    /// <summary>
    /// As on Android: a prohibited word rings. A site from the built-in adult list rings too; a site the
    /// person added by hand only gets the block card.
    /// </summary>
    public static bool Rings(string reason)
    {
        if (reason.StartsWith("palabra ", StringComparison.Ordinal)) return true;
        return AdultDomains.All.Any(domain => reason == $"sitio «{domain}»");
    }

    /// <summary>One looping second as a WAV file: four harsh two-tone beeps with short gaps.</summary>
    public static byte[] Wav()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        const int data = SampleRate * 2;
        writer.Write("RIFF"u8);
        writer.Write(36 + data);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);       // PCM
        writer.Write((short)1);       // mono
        writer.Write(SampleRate);
        writer.Write(SampleRate * 2); // bytes per second
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(data);

        const int beep = SampleRate / 4, sounding = (int)(beep * 0.8);
        for (var i = 0; i < SampleRate; i++)
        {
            var frequency = i / beep % 2 == 0 ? 1900.0 : 1400.0;
            var square = Math.Sin(2 * Math.PI * frequency * i / SampleRate) >= 0 ? 1 : -1;
            writer.Write((short)(i % beep < sounding ? square * short.MaxValue * 0.9 : 0));
        }
        writer.Flush();
        return stream.ToArray();
    }
}

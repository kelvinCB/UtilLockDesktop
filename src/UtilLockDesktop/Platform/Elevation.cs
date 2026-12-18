using System.ComponentModel;
using System.Diagnostics;

namespace UtilLock.Desktop.Platform;

public static class Elevation
{
    private const int ErrorCancelled = 1223;

    /// <summary>Relaunches this program as administrator (UAC prompt). False if it failed or was cancelled.</summary>
    public static bool Run(params string[] arguments)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = true,
            Verb = "runas",
            Arguments = string.Join(' ', arguments.Select(a => $"\"{a}\"")),
        };
        try
        {
            using var process = Process.Start(info)!;
            process.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return false;
        }
    }
}

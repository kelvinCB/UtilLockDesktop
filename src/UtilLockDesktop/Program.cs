using System.Windows;
using UtilLock.Desktop.Core;
using UtilLock.Desktop.Platform;
using UtilLock.Desktop.UI;
using UtilLock.Desktop.Watch;

namespace UtilLock.Desktop;

internal static class Program
{
    private const string InstanceName = "UtilLockDesktop.SingleInstance";
    private const string ShowSignalName = "UtilLockDesktop.Show";

    [STAThread]
    private static int Main(string[] args)
    {
        return args switch
        {
            ["--apply", var configPath] => Elevated(() => SystemBlocker.Apply(AppConfig.Load(configPath))),
            ["--remove"] => Elevated(SystemBlocker.Remove),
            // Design aid: pictures of every screen, with pretend system actions.
            ["--ui-preview", var directory] => RunDesignAid(directory, () => Preview.RunAsync(directory)),
            ["--ui-watch-test", var configPath, var seconds, var resultPath] => RunDesignAid(
                Path.GetDirectoryName(Path.GetFullPath(resultPath))!,
                () => Preview.WatchAsync(configPath, int.Parse(seconds), resultPath)),
            // Test aid: the real camera page with the browser's pretend camera; no real camera is used.
            ["--camera-test", var directory] => RunDesignAid(directory, () => Preview.CameraAsync(directory)),
            // Test aid: watch browsers with the given rules for some seconds, without touching the system.
            ["--watch-test", var configPath, var seconds, var logPath] => WatchTest(configPath, int.Parse(seconds), logPath),
            _ => RunApp(args.Contains("--tray")),
        };
    }

    private static int Elevated(Action action)
    {
        try
        {
            action();
            return 0;
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show("UtilLock no pudo cambiar el sistema:\n\n" + ex.Message, "UtilLock",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }

    private static int WatchTest(string configPath, int seconds, string logPath)
    {
        var gate = new object();
        void Log(string line)
        {
            lock (gate) File.AppendAllText(logPath, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
        }

        using var watcher = new BrowserWatcher(BlockRules.From(AppConfig.Load(configPath)));
        watcher.Blocked += reason => Log("BLOQUEADO " + reason);
        watcher.Error += message => Log("ERROR " + message);
        Log("inicio");
        watcher.Start();
        Thread.Sleep(TimeSpan.FromSeconds(seconds));
        Log("fin");
        return 0;
    }

    private static System.Windows.Application CreateApplication()
    {
        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/UtilLockDesktop;component/UI/Theme.xaml"),
        });
        return app;
    }

    private static int RunDesignAid(string errorDirectory, Func<Task<bool>> run)
    {
        var app = CreateApplication();
        var code = 1;
        app.Startup += async (_, _) =>
        {
            try { code = await run() ? 0 : 1; }
            catch (Exception ex) { File.WriteAllText(Path.Combine(errorDirectory, "error.txt"), ex.ToString()); }
            app.Shutdown();
        };
        app.Run();
        return code;
    }

    private static int RunApp(bool startHidden)
    {
        using var mutex = new Mutex(initiallyOwned: true, InstanceName, out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        if (!first)
        {
            show.Set();
            return 0;
        }

        var app = CreateApplication();
        var window = new MainWindow(new SystemActions());
        using var tray = new TrayIcon(window);
        var registration = ThreadPool.RegisterWaitForSingleObject(
            show, (_, _) => window.Dispatcher.BeginInvoke(window.ShowFromTray), null, Timeout.Infinite, executeOnlyOnce: false);
        if (!startHidden) window.Show();
        app.Run();
        registration.Unregister(null);
        return 0;
    }
}

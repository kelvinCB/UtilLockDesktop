using System.Text.Json;
using UtilLock.Desktop.Core;
using UtilLock.Desktop.Platform;
using UtilLock.Desktop.Watch;

namespace UtilLock.Desktop.UI;

/// <summary>Everything the window does outside itself, so the preview can run without touching Windows.</summary>
internal interface IAppActions
{
    AppConfig Load();
    void Save(AppConfig config);
    bool IsApplied();
    bool IsStale(AppConfig config);
    bool HasSystemChanges();
    Task<bool> ApplyAsync();
    Task<bool> RemoveAsync();
    void SetAutostart(bool enabled);
    IDisposable StartWatcher(BlockRules rules, Action<string> blocked);
    void UpdateWatcher(IDisposable watcher, BlockRules rules);
    int BlocksToday { get; }
    void CountBlock();
    /// <summary>Rings until disposed.</summary>
    IDisposable StartAlarm();
    /// <summary>The camera for one visit to the push-up counter.</summary>
    ICameraFeed CreateCamera();
    /// <summary>Push-ups it costs to weaken an active protection; 0 when it is free.</summary>
    int StopReps { get; }
}

internal sealed class SystemActions : IAppActions
{
    /// <summary>Only a number per day is stored: never addresses or words.</summary>
    private sealed record Stats(string Day, int Blocks);

    private static string StatsPath => Path.Combine(AppConfig.DefaultDirectory, "stats.json");
    private static string Today => DateTime.Now.ToString("yyyy-MM-dd");

    public AppConfig Load() => AppConfig.Load(AppConfig.DefaultPath);
    public void Save(AppConfig config) => config.Save(AppConfig.DefaultPath);
    public bool IsApplied() => SystemBlocker.IsApplied();
    public bool IsStale(AppConfig config) => SystemBlocker.IsStale(config);
    public bool HasSystemChanges() => SystemBlocker.HasChanges();
    public Task<bool> ApplyAsync() => Task.Run(() => Elevation.Run("--apply", AppConfig.DefaultPath));
    public Task<bool> RemoveAsync() => Task.Run(() => Elevation.Run("--remove"));
    public void SetAutostart(bool enabled) => Autostart.Set(enabled);

    public IDisposable StartAlarm() => new PushUpAlarm();
    public ICameraFeed CreateCamera() => new CameraFeed();
    public int StopReps => StopRules.Required;

    public IDisposable StartWatcher(BlockRules rules, Action<string> blocked)
    {
        var watcher = new BrowserWatcher(rules);
        watcher.Blocked += blocked;
        watcher.Start();
        return watcher;
    }

    public void UpdateWatcher(IDisposable watcher, BlockRules rules) => ((BrowserWatcher)watcher).Update(rules);

    public int BlocksToday
    {
        get
        {
            try
            {
                var stats = JsonSerializer.Deserialize<Stats>(File.ReadAllText(StatsPath));
                return stats?.Day == Today ? stats.Blocks : 0;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return 0; }
        }
    }

    public void CountBlock()
    {
        var next = new Stats(Today, BlocksToday + 1);
        try
        {
            Directory.CreateDirectory(AppConfig.DefaultDirectory);
            File.WriteAllText(StatsPath, JsonSerializer.Serialize(next));
        }
        // A counter is never worth interrupting the block for.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

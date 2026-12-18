using System.Text.Json;

namespace UtilLock.Desktop.Core;

public sealed class AppConfig
{
    public bool Enabled { get; set; }
    public List<string> Keywords { get; set; } = ["games", "xxx", "porn", "onlyfans", "putitas"];
    public List<string> Domains { get; set; } = [];
    public bool BlockAdultList { get; set; } = true;
    public bool FamilyDns { get; set; }

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UtilLockDesktop");

    public static string DefaultPath => Path.Combine(DefaultDirectory, "config.json");

    public static AppConfig Load(string path)
    {
        if (!File.Exists(path)) return new AppConfig();
        try
        {
            return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path)) ?? new AppConfig();
        }
        catch (JsonException)
        {
            // Keep the unreadable file for inspection instead of silently overwriting it.
            File.Copy(path, path + ".roto", overwrite: true);
            return new AppConfig();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }
}

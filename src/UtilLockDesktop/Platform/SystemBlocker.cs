using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using UtilLock.Desktop.Core;

namespace UtilLock.Desktop.Platform;

/// <summary>Record of every change made to Windows, so it can be undone exactly.</summary>
public sealed class AppliedState
{
    public string Signature { get; set; } = "";
    public List<PolicyValue> PolicyValues { get; set; } = [];
    public List<DnsBackup> Dns { get; set; } = [];
}

/// <summary>Kind is null when the value did not exist before.</summary>
public sealed record PolicyValue(string Key, string Name, string Written, string? PreviousValue, string? Kind);

public sealed record DnsBackup(int InterfaceIndex, string Alias, List<string> StaticServers);

public static class SystemBlocker
{
    private const string Chrome = @"SOFTWARE\Policies\Google\Chrome";
    private const string Edge = @"SOFTWARE\Policies\Microsoft\Edge";
    private const string Brave = @"SOFTWARE\Policies\BraveSoftware\Brave";
    private const string Firefox = @"SOFTWARE\Policies\Mozilla\Firefox";

    private static readonly string[] FamilyServers =
        ["1.1.1.3", "1.0.0.3", "2606:4700:4700::1113", "2606:4700:4700::1003"];

    public static string HostsPath =>
        Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");

    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "UtilLockDesktop");

    private static string StatePath => Path.Combine(DataDirectory, "applied.json");

    /// <summary>True only when the last apply finished completely.</summary>
    public static bool IsApplied() => File.Exists(StatePath) && LoadState().Signature.Length > 0;

    /// <summary>True when something in Windows is still changed, even if only partly.</summary>
    public static bool HasChanges() => File.Exists(StatePath) ||
        (File.Exists(HostsPath) && HostsFile.HasBlock(ReadHosts()));

    /// <summary>True when the system layer was applied with different rules than these.</summary>
    public static bool IsStale(AppConfig config) => IsApplied() && LoadState().Signature != SignatureOf(config);

    public static string SignatureOf(AppConfig config)
    {
        var rules = BlockRules.From(config);
        var text = string.Join('|', rules.Domains.Order()) + "#" + string.Join('|', rules.Keywords.Order()) +
                   "#" + config.FamilyDns;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    public static void Apply(AppConfig config)
    {
        Remove();
        Directory.CreateDirectory(DataDirectory);
        var rules = BlockRules.From(config);
        var state = new AppliedState { Signature = "" };
        SaveState(state);

        BackupHosts();
        WriteHosts(HostsFile.Apply(ReadHosts(), rules.Domains));

        foreach (var (key, exe) in ChromiumBrowsers())
        {
            if (!exe.Any(File.Exists)) continue;
            AddList(state, key + @"\URLBlocklist", rules.Domains);
            // Secure DNS would let the browser skip the family DNS.
            if (config.FamilyDns) Set(state, key, "DnsOverHttpsMode", "off", RegistryValueKind.String);
        }

        if (IsFirefoxInstalled())
        {
            var patterns = rules.Domains.Select(d => $"*://*.{d}/*")
                .Concat(rules.Keywords.Where(k => k.All(char.IsAsciiLetterOrDigit)).Select(k => $"*://*/*{k}*"));
            AddList(state, Firefox + @"\WebsiteFilter\Block", patterns);
            if (config.FamilyDns)
            {
                Set(state, Firefox + @"\DNSOverHTTPS", "Enabled", "0", RegistryValueKind.DWord);
                Set(state, Firefox + @"\DNSOverHTTPS", "Locked", "1", RegistryValueKind.DWord);
            }
        }

        if (config.FamilyDns) ApplyDns(state);

        Run("ipconfig.exe", "/flushdns");
        state.Signature = SignatureOf(config);
        SaveState(state);
    }

    public static void Remove()
    {
        var content = File.Exists(HostsPath) ? ReadHosts() : "";
        if (HostsFile.HasBlock(content)) WriteHosts(HostsFile.Remove(content));

        if (!File.Exists(StatePath))
        {
            Run("ipconfig.exe", "/flushdns");
            return;
        }

        var state = LoadState();
        using (var root = OpenRoot())
        {
            foreach (var value in Enumerable.Reverse(state.PolicyValues))
            {
                using (var key = root.OpenSubKey(value.Key, writable: true))
                {
                    // Leave the value alone if somebody else changed it after us.
                    if (key?.GetValue(value.Name)?.ToString() == value.Written)
                    {
                        if (value.Kind is null) key.DeleteValue(value.Name);
                        else
                        {
                            var kind = Enum.Parse<RegistryValueKind>(value.Kind);
                            key.SetValue(value.Name, Typed(value.PreviousValue!, kind), kind);
                        }
                    }
                }
                DeleteIfEmpty(root, value.Key);
            }
        }

        foreach (var dns in state.Dns) RestoreDns(dns);

        Run("ipconfig.exe", "/flushdns");
        File.Delete(StatePath);
    }

    private static IEnumerable<(string Key, string[] Exe)> ChromiumBrowsers()
    {
        yield return (Chrome, InstallPaths(@"Google\Chrome\Application\chrome.exe"));
        yield return (Edge, InstallPaths(@"Microsoft\Edge\Application\msedge.exe"));
        yield return (Brave, InstallPaths(@"BraveSoftware\Brave-Browser\Application\brave.exe"));
    }

    private static bool IsFirefoxInstalled() => InstallPaths(@"Mozilla Firefox\firefox.exe").Any(File.Exists);

    private static string[] InstallPaths(string relative) => new[]
    {
        Environment.SpecialFolder.ProgramFiles,
        Environment.SpecialFolder.ProgramFilesX86,
        Environment.SpecialFolder.LocalApplicationData,
    }.Select(f => Path.Combine(Environment.GetFolderPath(f), relative)).ToArray();

    private static RegistryKey OpenRoot() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    private static object Typed(string value, RegistryValueKind kind) =>
        kind == RegistryValueKind.DWord ? int.Parse(value) : value;

    /// <summary>Appends entries to a numbered policy list, keeping whatever was already there.</summary>
    private static void AddList(AppliedState state, string path, IEnumerable<string> entries)
    {
        using var root = OpenRoot();
        using var key = root.CreateSubKey(path, writable: true);
        var names = key.GetValueNames().ToHashSet();
        var next = 1;
        foreach (var entry in entries)
        {
            while (names.Contains(next.ToString())) next++;
            var name = next.ToString();
            names.Add(name);
            state.PolicyValues.Add(new PolicyValue(path, name, entry, null, null));
            SaveState(state);
            key.SetValue(name, entry, RegistryValueKind.String);
        }
    }

    private static void Set(AppliedState state, string path, string name, string value, RegistryValueKind kind)
    {
        using var root = OpenRoot();
        using var key = root.CreateSubKey(path, writable: true);
        var previous = key.GetValue(name);
        state.PolicyValues.Add(new PolicyValue(path, name, value, previous?.ToString(),
            previous is null ? null : key.GetValueKind(name).ToString()));
        SaveState(state);
        key.SetValue(name, Typed(value, kind), kind);
    }

    private static void DeleteIfEmpty(RegistryKey root, string path)
    {
        while (path.Length > 0 && !path.Equals(@"SOFTWARE\Policies", StringComparison.OrdinalIgnoreCase))
        {
            using (var key = root.OpenSubKey(path))
            {
                if (key is null || key.ValueCount > 0 || key.SubKeyCount > 0) return;
            }
            root.DeleteSubKey(path, throwOnMissingSubKey: false);
            path = path[..Math.Max(path.LastIndexOf('\\'), 0)];
        }
    }

    private static void ApplyDns(AppliedState state)
    {
        var output = PowerShell(
            "Get-NetAdapter -Physical | ForEach-Object { '{0}|{1}|{2}' -f $_.ifIndex, $_.InterfaceGuid, $_.Name }");
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('|', 3);
            if (parts.Length != 3 || !int.TryParse(parts[0], out var index)) continue;
            var previous = StaticDns("Tcpip", parts[1]).Concat(StaticDns("Tcpip6", parts[1])).ToList();
            state.Dns.Add(new DnsBackup(index, parts[2], previous));
            SaveState(state);
            PowerShell($"Set-DnsClientServerAddress -InterfaceIndex {index} -ServerAddresses {Quote(FamilyServers)}");
        }
    }

    /// <summary>DNS servers typed by hand for an adapter; empty when they come from the router.</summary>
    private static IEnumerable<string> StaticDns(string stack, string guid)
    {
        using var root = OpenRoot();
        using var key = root.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{stack}\Parameters\Interfaces\{guid}");
        var value = key?.GetValue("NameServer") as string ?? "";
        return value.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
    }

    private static void RestoreDns(DnsBackup backup)
    {
        PowerShell($"Set-DnsClientServerAddress -InterfaceIndex {backup.InterfaceIndex} -ResetServerAddresses");
        var servers = backup.StaticServers.Where(s => System.Net.IPAddress.TryParse(s, out _)).ToArray();
        if (servers.Length > 0)
            PowerShell($"Set-DnsClientServerAddress -InterfaceIndex {backup.InterfaceIndex} -ServerAddresses {Quote(servers)}");
    }

    private static string Quote(IEnumerable<string> values) => string.Join(',', values.Select(v => $"'{v}'"));

    private static string PowerShell(string command) =>
        Run(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            "-NoProfile", "-NonInteractive", "-Command", "$ErrorActionPreference='Stop'; " + command);

    private static string Run(string file, params string[] arguments)
    {
        var path = Path.IsPathRooted(file) ? file : Path.Combine(Environment.SystemDirectory, file);
        var info = new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{Path.GetFileName(path)} falló: {errors.Result.Trim()}");
        return output;
    }

    // The hosts file is treated as raw bytes (Latin1) so existing content keeps its exact encoding.
    private static string ReadHosts() => File.ReadAllText(HostsPath, Encoding.Latin1);

    private static void WriteHosts(string content) => File.WriteAllText(HostsPath, content, Encoding.Latin1);

    private static void BackupHosts()
    {
        var backup = Path.Combine(DataDirectory, "hosts.antes-de-utillock");
        if (!File.Exists(backup) && File.Exists(HostsPath)) File.Copy(HostsPath, backup);
    }

    private static AppliedState LoadState() =>
        JsonSerializer.Deserialize<AppliedState>(File.ReadAllText(StatePath)) ?? new AppliedState();

    private static void SaveState(AppliedState state) =>
        File.WriteAllText(StatePath, JsonSerializer.Serialize(state, new JsonSerializerOptions { WriteIndented = true }));
}

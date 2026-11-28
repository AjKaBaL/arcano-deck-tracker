using System.Diagnostics;
using Microsoft.Win32;

namespace Arcano.Core.Logs;

public static class HearthstonePaths
{
    /// <summary>Finds the Hearthstone install folder: the running game, then the uninstall registry, then usual places.</summary>
    public static string? FindInstallDir(string? configured = null)
    {
        if (IsInstall(configured)) return configured;
        try
        {
            foreach (var p in Process.GetProcessesByName("Hearthstone"))
            {
                try { var dir = Path.GetDirectoryName(p.MainModule?.FileName); if (IsInstall(dir)) return dir; } catch { }
            }
        }
        catch { }
        if (OperatingSystem.IsWindows())
        {
            foreach (var key in new[] { @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Hearthstone",
                                         @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Hearthstone" })
            {
                try
                {
                    using var k = Registry.LocalMachine.OpenSubKey(key);
                    var dir = k?.GetValue("InstallLocation") as string;
                    if (IsInstall(dir)) return dir;
                }
                catch { }
            }
        }
        foreach (var dir in new[] { @"C:\Program Files (x86)\Hearthstone", @"C:\Program Files\Hearthstone", @"D:\Hearthstone", @"D:\Games\Hearthstone" })
            if (IsInstall(dir)) return dir;
        return null;
    }

    static bool IsInstall(string? dir) => !string.IsNullOrEmpty(dir) && Directory.Exists(dir)
        && (File.Exists(Path.Combine(dir, "Hearthstone.exe")) || Directory.Exists(Path.Combine(dir, "Hearthstone_Data")));

    /// <summary>The game makes a new Logs\Hearthstone_yyyy_MM_dd_HH_mm_ss folder each time it starts.</summary>
    public static string? NewestLogFolder(string installDir)
    {
        var logs = Path.Combine(installDir, "Logs");
        if (!Directory.Exists(logs)) return null;
        var newest = Directory.GetDirectories(logs, "Hearthstone_*").OrderByDescending(d => d, StringComparer.Ordinal).FirstOrDefault();
        return newest ?? logs;
    }

    public static string LogConfigPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Blizzard", "Hearthstone", "log.config");

    static readonly string[] NeededSections = ["Power", "Decks", "LoadingScreen", "Arena", "Achievements", "FullScreenFX"];

    /// <summary>Makes sure the game writes the logs we read. Returns true when the file had to change
    /// (the game must then be restarted once).</summary>
    public static bool EnsureLogConfig()
    {
        var path = LogConfigPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var text = File.Exists(path) ? File.ReadAllText(path) : "";
        var changed = false;
        foreach (var s in NeededSections)
        {
            if (text.Contains($"[{s}]", StringComparison.OrdinalIgnoreCase)) continue;
            text += $"{(text.EndsWith('\n') || text.Length == 0 ? "" : "\n")}[{s}]\nLogLevel=1\nFilePrinting=true\nConsolePrinting=false\nScreenPrinting=false\nVerbose={(s == "Power" ? "true" : "false")}\n";
            changed = true;
        }
        if (changed) File.WriteAllText(path, text);
        return changed;
    }

    public static bool IsGameRunning()
    {
        try { return Process.GetProcessesByName("Hearthstone").Length > 0; } catch { return false; }
    }
}

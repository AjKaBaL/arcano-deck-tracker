using System.Diagnostics;
using System.Text.Json;

namespace Arcano.Core.Updates;

public sealed record UpstreamRelease(string Version, string Title, string Notes, DateTimeOffset Published, string Url);

/// <summary>
/// Notices when the original Hearthstone Deck Tracker gets a new version (installed copy or a GitHub release) and
/// keeps its release notes, so new game features show up here as a checklist. Game data itself (new cards, balance
/// changes) arrives through <see cref="Cards.CardDatabase.UpdateAsync"/> without waiting for anything.
/// </summary>
public static class UpstreamWatcher
{
    public const string Repo = "HearthSim/Hearthstone-Deck-Tracker";

    public static string? InstalledVersion()
    {
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HearthstoneDeckTracker", "current", "HearthstoneDeckTracker.exe");
        try { return File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).FileVersion : null; } catch { return null; }
    }

    public static async Task<List<UpstreamRelease>> RecentReleasesAsync(HttpClient http, int count = 10, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases?per_page={count}");
        req.Headers.UserAgent.ParseAdd("Arcano-Deck-Tracker");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var resp = await http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var list = new List<UpstreamRelease>();
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var d) && d.GetBoolean()) continue;
            var tag = r.GetProperty("tag_name").GetString() ?? "";
            list.Add(new UpstreamRelease(tag.TrimStart('v'), r.GetProperty("name").GetString() ?? tag,
                CleanNotes(r.GetProperty("body").GetString() ?? ""),
                r.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String ? p.GetDateTimeOffset() : DateTimeOffset.MinValue,
                r.GetProperty("html_url").GetString() ?? ""));
        }
        return list;
    }

    /// <summary>Keeps the notes readable and drops Battlegrounds-only lines (that mode is not tracked here).</summary>
    public static string CleanNotes(string body)
    {
        var lines = body.Replace("\r", "").Split('\n')
            .Where(l => !l.Contains("Battlegrounds", StringComparison.OrdinalIgnoreCase) && !l.Contains("Bob's Buddy", StringComparison.OrdinalIgnoreCase)
                        && !l.Contains("Tier7", StringComparison.OrdinalIgnoreCase) && !l.Contains("Mercenaries", StringComparison.OrdinalIgnoreCase))
            .Select(l => l.TrimEnd());
        return string.Join("\n", lines).Trim();
    }
}

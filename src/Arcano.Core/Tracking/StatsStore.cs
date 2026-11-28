using System.Text.Json;

namespace Arcano.Core.Tracking;

public enum GameResult { Win, Loss, Tie, Unknown }

public sealed class GameRecord
{
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset End { get; set; }
    public string DeckName { get; set; } = "";
    public long DeckId { get; set; }
    public string MyClass { get; set; } = "";
    public string OpponentClass { get; set; } = "";
    public string OpponentName { get; set; } = "";
    public GameResult Result { get; set; }
    public int Turns { get; set; }
    public string GameType { get; set; } = "";
    public string Format { get; set; } = "";
    public bool WentFirst { get; set; }
    public List<string> OpponentCards { get; set; } = [];
    /// <summary>Collectible cards from the opponent's deck seen this game (card id → copies).</summary>
    public Dictionary<string, int> OpponentDeck { get; set; } = new();

    public TimeSpan Duration => End - Start;
}

public sealed class StatsStore
{
    readonly string _path;
    readonly object _lock = new();
    public List<GameRecord> Games { get; private set; } = [];
    public event Action? Changed;

    public StatsStore(string path)
    {
        _path = path;
        if (File.Exists(path))
            try { Games = JsonSerializer.Deserialize<List<GameRecord>>(File.ReadAllText(path)) ?? []; } catch { Games = []; }
    }

    public void Add(GameRecord r)
    {
        lock (_lock)
        {
            // The same game can be read twice (log replay): keep one.
            if (Games.Any(g => Math.Abs((g.Start - r.Start).TotalSeconds) < 5 && g.OpponentClass == r.OpponentClass)) return;
            Games.Add(r);
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(Games, new JsonSerializerOptions { WriteIndented = true }));
        }
        Changed?.Invoke();
    }

    public void Clear()
    {
        lock (_lock) { Games.Clear(); File.WriteAllText(_path, "[]"); }
        Changed?.Invoke();
    }

    public static (int Wins, int Losses, double Rate) Summary(IEnumerable<GameRecord> games)
    {
        int w = 0, l = 0;
        foreach (var g in games) { if (g.Result == GameResult.Win) w++; else if (g.Result == GameResult.Loss) l++; }
        return (w, l, w + l == 0 ? 0 : (double)w / (w + l));
    }
}

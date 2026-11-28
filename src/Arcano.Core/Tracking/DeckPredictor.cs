using Arcano.Core.Cards;
using Arcano.Core.Game;

namespace Arcano.Core.Tracking;

/// <summary>A past opponent deck that matches what this opponent has shown, and the cards of it still to come.</summary>
public sealed record DeckPrediction(int Matches, DateTimeOffset LastSeen, int Common, int SeenNow, List<(CardInfo Card, int Count)> Upcoming);

/// <summary>
/// Compares the cards the opponent has shown this game with the opponent decks saved from your earlier games
/// (same class). When enough of them match, the cards of those decks not seen yet are probably still in their deck.
/// </summary>
public static class DeckPredictor
{
    /// <summary>At least this many matching cards, covering at least this share of what was shown.</summary>
    const int MinCommon = 3;
    const double MinShare = 0.6;

    public static DeckPrediction? Predict(GameState g, CardDatabase db, IEnumerable<GameRecord> history)
    {
        var cls = g.Opponent.HeroClass(db);
        if (cls.Length == 0) return null;
        var seen = OpponentDecks.Seen(g, db);
        int seenTotal = seen.Values.Sum();
        if (seenTotal < MinCommon) return null;

        // Reprints (CORE_…) count as the same card: compare by name.
        string Key(string id) => db.Get(id)?.Name ?? id;
        var seenByName = seen.GroupBy(kv => Key(kv.Key)).ToDictionary(gr => gr.Key, gr => gr.Sum(x => x.Value));

        var matches = new List<(GameRecord Game, int Common, Dictionary<string, (string Id, int Count)> Deck)>();
        foreach (var r in history)
        {
            if (r.OpponentClass != cls) continue;
            var deck = (r.OpponentDeck.Count > 0 ? r.OpponentDeck : r.OpponentCards.ToDictionary(id => id, _ => 1))
                .Where(kv => db.Get(kv.Key) is { Collectible: true })
                .GroupBy(kv => Key(kv.Key))
                .ToDictionary(gr => gr.Key, gr => (gr.First().Key, gr.Sum(x => x.Value)));
            int common = seenByName.Sum(kv => deck.TryGetValue(kv.Key, out var d) ? Math.Min(kv.Value, d.Item2) : 0);
            if (common >= MinCommon && common >= MinShare * seenTotal) matches.Add((r, common, deck));
        }
        if (matches.Count == 0) return null;

        // Use the best few matches: a card counts with the most copies any of them showed.
        var top = matches.OrderByDescending(m => m.Common).ThenByDescending(m => m.Game.End).Take(3).ToList();
        var merged = new Dictionary<string, (string Id, int Count)>();
        foreach (var m in top)
            foreach (var (name, (id, n)) in m.Deck)
                if (!merged.TryGetValue(name, out var cur) || n > cur.Count) merged[name] = (id, n);

        var upcoming = merged
            .Select(kv => (Card: db.Get(kv.Value.Id)!, Count: kv.Value.Count - seenByName.GetValueOrDefault(kv.Key)))
            .Where(x => x.Card != null && x.Count > 0)
            .Select(x => (x.Card, Math.Min(x.Count, x.Card.Rarity == "LEGENDARY" ? 1 : 2)))
            .OrderBy(x => x.Card.Cost).ThenBy(x => x.Card.Name).ToList();
        if (upcoming.Count == 0) return null;
        return new DeckPrediction(matches.Count, top.Max(m => m.Game.End), top[0].Common, seenTotal, upcoming);
    }
}

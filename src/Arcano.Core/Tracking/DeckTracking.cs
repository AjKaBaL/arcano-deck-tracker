using Arcano.Core.Cards;
using Arcano.Core.Decks;
using Arcano.Core.Game;

namespace Arcano.Core.Tracking;

public sealed record TrackedCard(CardInfo Card, int Remaining, int Total, double DrawChance, bool Created, bool Drawn);

public sealed record OpponentHandCard(int Slot, int? TurnDrawn, bool Mulliganed, CardInfo? Known, CardInfo? CreatedBy, bool IsCoin);

public sealed record PlayedEntry(int Turn, CardInfo Card, bool Created);

/// <summary>One active opponent Secret: the card when known, or what it can still be.</summary>
public sealed record SecretView(int Index, CardInfo? Known, List<CardInfo> Possible, int RuledOutCount);

public static class DeckTracking
{
    /// <summary>Your cards still in the deck. With a known deck list: list minus the original cards that left the deck.
    /// Cards shuffled in during the game are shown too when known.</summary>
    public static (List<TrackedCard> Cards, int DeckSize) MyDeck(GameState g, Deck? deck, CardDatabase db)
    {
        var me = g.Me;
        int deckSize = me.Deck.Count;
        var result = new List<TrackedCard>();
        var left = new Dictionary<string, int>(StringComparer.Ordinal);   // original cards that left the deck
        foreach (var e in me.All)
        {
            if (e.InitialZone != "DECK" || e.IsCreated || e.InDeck) continue;
            var id = e.KnownCardId;
            if (string.IsNullOrEmpty(id)) continue;
            left[id] = left.GetValueOrDefault(id) + 1;
        }
        if (deck != null)
        {
            foreach (var (card, count) in deck.Resolve(db))
            {
                var drawn = left.GetValueOrDefault(card.Id);
                // Cards sharing the same dbf but a different id (e.g. CORE_ reprints) count toward each other.
                int remaining = Math.Max(0, count - drawn);
                double chance = deckSize > 0 ? (double)remaining / deckSize : 0;
                result.Add(new TrackedCard(card, remaining, count, chance, false, remaining < count));
            }
        }
        else
        {
            foreach (var (id, n) in left)
            {
                var c = db.Get(id);
                if (c != null) result.Add(new TrackedCard(c, 0, n, 0, false, true));
            }
        }
        // Known cards created into the deck this game.
        foreach (var grp in me.Deck.Where(e => e.IsCreated && !string.IsNullOrEmpty(e.KnownCardId)).GroupBy(e => e.KnownCardId))
        {
            var c = db.Get(grp.Key);
            if (c != null) result.Add(new TrackedCard(c, grp.Count(), grp.Count(), deckSize > 0 ? (double)grp.Count() / deckSize : 0, true, false));
        }
        return (result.OrderBy(t => t.Card.Cost).ThenBy(t => t.Card.Name).ToList(), deckSize);
    }

    /// <summary>Cards put into your deck during the game whose identity the game hasn't shown you.</summary>
    public static int UnknownAddedToDeck(GameState g) =>
        g.Me.Deck.Count(e => e.IsCreated && string.IsNullOrEmpty(e.KnownCardId));

    public static List<OpponentHandCard> OpponentHand(GameState g, CardDatabase db)
    {
        var list = new List<OpponentHandCard>();
        int slot = 1;
        foreach (var e in g.Opponent.Hand)
        {
            var known = db.Get(e.KnownCardId);
            var creatorId = e["CREATOR"];
            var creator = creatorId != 0 ? db.Get(g.Get(creatorId)?.KnownCardId) : null;
            bool coin = e.KnownCardId.Contains("COIN");
            int? turn = e.TurnEnteredHand.HasValue ? (e.TurnEnteredHand.Value + 1) / 2 : null;
            list.Add(new OpponentHandCard(slot++, turn, e.Mulliganed, known, creator, coin));
        }
        return list;
    }

    /// <summary>Cards the opponent played or revealed, in order.</summary>
    public static List<PlayedEntry> OpponentPlayed(GameState g, CardDatabase db)
    {
        var opp = g.OpponentPlayerId;
        var list = new List<PlayedEntry>();
        var seen = new HashSet<int>();
        foreach (var p in g.Plays)
        {
            var e = g.Get(p.EntityId);
            if (e == null || p.PlayerId != opp || !seen.Add(e.Id)) continue;
            var c = db.Get(e.KnownCardId);
            if (c == null || c.Type == "HERO_POWER") continue;
            list.Add(new PlayedEntry((p.Turn + 1) / 2, c, e.IsCreated));
        }
        return list;
    }

    /// <summary>Each active opponent Secret: known when revealed, otherwise the class's secrets that the actions taken
    /// this game haven't ruled out (e.g. you played a minion and it didn't go off → not a "when you play a minion" one).</summary>
    public static List<SecretView> Secrets(GameState g, CardDatabase db)
    {
        var list = new List<SecretView>();
        int n = 1;
        foreach (var s in g.Opponent.Secrets.Where(x => x.Has("SECRET")).OrderBy(x => x.ZonePosition))
        {
            var known = db.Get(s.KnownCardId);
            if (known != null) { list.Add(new SecretView(n++, known, [], 0)); continue; }
            var ruled = g.SecretInfo.RuledOut.GetValueOrDefault(s.Id);
            var all = SecretTracker.Candidates(g, s, db, SecretTrigger.None);
            var possible = SecretTracker.Candidates(g, s, db, ruled);
            list.Add(new SecretView(n++, null, possible, all.Count - possible.Count));
        }
        return list;
    }
}

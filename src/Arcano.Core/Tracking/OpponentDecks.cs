using Arcano.Core.Cards;
using Arcano.Core.Decks;
using Arcano.Core.Game;

namespace Arcano.Core.Tracking;

/// <summary>
/// Rebuilds the opponent's deck from what they showed in a game: every collectible card that started in their deck
/// and was seen (played, revealed, discarded…). Cards created during the game don't count.
/// </summary>
public static class OpponentDecks
{
    /// <summary>Card id → copies seen.</summary>
    public static Dictionary<string, int> Seen(GameState g, CardDatabase db)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var e in g.Opponent.All)
        {
            if (e.InitialZone != "DECK" || e.IsCreated) continue;
            var c = db.Get(e.KnownCardId);
            if (c == null || !c.Collectible || c.Type is "HERO_POWER" or "ENCHANTMENT") continue;
            result[c.Id] = result.GetValueOrDefault(c.Id) + 1;
        }
        return result;
    }

    // Basic hero of each class, used as the deck code's hero.
    static readonly Dictionary<string, string> HeroCard = new()
    {
        ["WARRIOR"] = "HERO_01", ["SHAMAN"] = "HERO_02", ["ROGUE"] = "HERO_03", ["PALADIN"] = "HERO_04", ["HUNTER"] = "HERO_05",
        ["DRUID"] = "HERO_06", ["WARLOCK"] = "HERO_07", ["MAGE"] = "HERO_08", ["PRIEST"] = "HERO_09", ["DEMONHUNTER"] = "HERO_10",
        ["DEATHKNIGHT"] = "HERO_11",
    };

    public sealed record Export(string Text, string Code, int Known, List<(CardInfo Card, int Count)> Cards);

    /// <summary>Deck code (only the cards that were seen) plus a readable list, ready for the clipboard.
    /// Null when nothing useful was seen.</summary>
    public static Export? Build(GameRecord r, CardDatabase db)
    {
        var seen = r.OpponentDeck.Count > 0
            ? r.OpponentDeck
            // Games saved before this existed only kept the distinct card ids.
            : r.OpponentCards.ToDictionary(id => id, _ => 1);
        var cards = seen.Select(kv => (Card: db.Get(kv.Key), kv.Value))
                        .Where(x => x.Card is { Collectible: true } c && (c.CardClass == r.OpponentClass || c.CardClass == "NEUTRAL"
                                                                          || r.OpponentClass.Length == 0))
                        .Select(x => (x.Card!, Math.Min(x.Value, x.Card!.Rarity == "LEGENDARY" ? 1 : 2)))
                        .OrderBy(x => x.Item1.Cost).ThenBy(x => x.Item1.Name).ToList();
        if (cards.Count == 0 || !HeroCard.TryGetValue(r.OpponentClass, out var heroId) || db.Get(heroId) is not { } hero) return null;

        // Same card printed in several sets (CORE_ reprints…) must share one dbf id in the code.
        var byDbf = new Dictionary<int, int>();
        foreach (var (c, n) in cards) byDbf[c.DbfId] = byDbf.GetValueOrDefault(c.DbfId) + n;
        var format = r.Format.Contains("WILD", StringComparison.OrdinalIgnoreCase) ? DeckFormat.Wild : DeckFormat.Standard;
        var code = DeckCode.Encode(format, hero.DbfId, byDbf);
        int known = cards.Sum(x => x.Item2);
        var name = $"Oponente {ClassName(r.OpponentClass)} {r.End.LocalDateTime:dd-MM}";
        var lines = new List<string>
        {
            $"### {name}",
            $"# {known} de 30 cartas vistas na partida de {r.End.LocalDateTime:dd/MM HH:mm} — complete o resto no jogo",
        };
        lines.AddRange(cards.Select(x => $"# {x.Item2}x ({x.Item1.Cost}) {x.Item1.Name}"));
        lines.Add("#");
        lines.Add(code);
        return new Export(string.Join("\n", lines) + "\n", code, known, cards);
    }

    static string ClassName(string cls) => cls switch
    {
        "DEATHKNIGHT" => "Cavaleiro da Morte", "DEMONHUNTER" => "Caçador de Demônios", "DRUID" => "Druida", "HUNTER" => "Caçador",
        "MAGE" => "Mago", "PALADIN" => "Paladino", "PRIEST" => "Sacerdote", "ROGUE" => "Ladino", "SHAMAN" => "Xamã",
        "WARLOCK" => "Bruxo", "WARRIOR" => "Guerreiro", _ => cls,
    };
}

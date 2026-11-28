using System.Text.Json.Serialization;
using Arcano.Core.Cards;

namespace Arcano.Core.Decks;

public sealed class Deck
{
    public string Name { get; set; } = "";
    /// <summary>Hearthstone's own deck id when the deck came from the game (0 for imported codes).</summary>
    public long HearthstoneId { get; set; }
    public string Code { get; set; } = "";
    public string HeroClass { get; set; } = "";
    public string Format { get; set; } = "";
    /// <summary>DbfId → copies.</summary>
    public Dictionary<int, int> Cards { get; set; } = new();
    public DateTimeOffset LastSeen { get; set; } = DateTimeOffset.Now;
    public bool Archived { get; set; }

    [JsonIgnore] public int CardCount => Cards.Values.Sum();

    public static Deck FromCode(string code, string name, CardDatabase db, long hsId = 0)
    {
        var d = DeckCode.Decode(code);
        var hero = d.Heroes.Count > 0 ? db.GetByDbf(d.Heroes[0]) : null;
        return new Deck
        {
            Name = name, Code = code.Trim(), HearthstoneId = hsId,
            HeroClass = hero?.CardClass ?? "", Format = d.Format.ToString(),
            Cards = d.Cards.GroupBy(c => c.DbfId).ToDictionary(g => g.Key, g => g.Sum(x => x.Count)),
        };
    }

    public IEnumerable<(CardInfo Card, int Count)> Resolve(CardDatabase db) =>
        Cards.Select(kv => (db.GetByDbf(kv.Key), kv.Value))
             .Where(x => x.Item1 != null)
             .Select(x => (x.Item1!, x.Value))
             .OrderBy(x => x.Item1.Cost).ThenBy(x => x.Item1.Name);
}

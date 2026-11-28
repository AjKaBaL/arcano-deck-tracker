using System.Text.Json.Serialization;

namespace Arcano.Core.Cards;

/// <summary>One card definition. Names/text are in the display language; <see cref="TextEn"/> keeps the
/// English text, which the damage parser reads (its wording is stable across patches).</summary>
public sealed class CardInfo
{
    public string Id { get; set; } = "";
    public int DbfId { get; set; }
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public string TextEn { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string Type { get; set; } = "";        // MINION, SPELL, WEAPON, HERO, HERO_POWER, LOCATION, ENCHANTMENT
    public string CardClass { get; set; } = "";   // MAGE, ROGUE, ... NEUTRAL
    public string Rarity { get; set; } = "";
    public string Set { get; set; } = "";
    public int Cost { get; set; }
    public int? Attack { get; set; }
    public int? Health { get; set; }
    public int? Durability { get; set; }
    public int? Armor { get; set; }
    public bool Collectible { get; set; }
    public string[] Mechanics { get; set; } = [];
    public string[] Races { get; set; } = [];
    public string SpellSchool { get; set; } = "";

    [JsonIgnore] public bool IsMinion => Type == "MINION";
    [JsonIgnore] public bool IsSpell => Type == "SPELL";
    [JsonIgnore] public bool IsWeapon => Type == "WEAPON";
    [JsonIgnore] public bool IsSecret => Has("SECRET");
    public bool Has(string mechanic) => Array.IndexOf(Mechanics, mechanic) >= 0;

    /// <summary>Plain text (no markup) for tooltips.</summary>
    [JsonIgnore] public string PlainText => CardText.Clean(Text);

    public override string ToString() => $"{Name} ({Id})";
}

public static class CardText
{
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var t = text.Replace("[x]", "").Replace("\n", " ");
        t = System.Text.RegularExpressions.Regex.Replace(t, "<[^>]+>", "");
        t = t.Replace("$", "").Replace("#", "").Replace("_", " ");
        return System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ").Trim();
    }
}

/// <summary>What changed for one card between two card-data versions.</summary>
public sealed record CardChange(string CardId, string Name, CardChangeKind Kind, string Details);

public enum CardChangeKind { Added, Buffed, Nerfed, Changed, Removed }

namespace Arcano.Core.Game;

/// <summary>One game object (card, hero, player, the game itself) with the tags the server sent for it.</summary>
public sealed class Entity
{
    public Entity(int id) { Id = id; }

    public int Id { get; }
    public string CardId { get; set; } = "";
    public Dictionary<string, string> Tags { get; } = new(StringComparer.Ordinal);

    /// <summary>Zone the entity was created in (DECK for cards that started in a deck).</summary>
    public string? InitialZone { get; set; }
    /// <summary>Game turn on which it last entered the hand (null if never).</summary>
    public int? TurnEnteredHand { get; set; }
    public bool Mulliganed { get; set; }
    /// <summary>The card id seen last, kept when the card is hidden again (e.g. shuffled back).</summary>
    public string? LastKnownCardId { get; set; }

    public int this[string tag] => GetInt(tag);

    public int GetInt(string tag)
    {
        if (!Tags.TryGetValue(tag, out var v)) return 0;
        if (int.TryParse(v, out var n)) return n;
        return 0;
    }

    public string GetStr(string tag) => Tags.TryGetValue(tag, out var v) ? v : "";
    public bool Has(string tag) => GetInt(tag) != 0;

    public string Zone => GetStr("ZONE");
    public string CardType => GetStr("CARDTYPE");
    public int Controller => GetInt("CONTROLLER");
    public int ZonePosition => GetInt("ZONE_POSITION");
    public int Attack => GetInt("ATK");
    public int Health => GetInt("HEALTH") - GetInt("DAMAGE");
    public int MaxHealth => GetInt("HEALTH");
    public int Armor => GetInt("ARMOR");
    public int Cost => GetInt("COST");
    public bool IsMinion => CardType == "MINION";
    public bool IsHero => CardType == "HERO";
    public bool IsSpell => CardType == "SPELL";
    public bool IsWeapon => CardType == "WEAPON";
    public bool IsHeroPower => CardType == "HERO_POWER";
    public bool IsLocation => CardType == "LOCATION";
    public bool IsEnchantment => CardType == "ENCHANTMENT";
    public bool InPlay => Zone == "PLAY";
    public bool InHand => Zone == "HAND";
    public bool InDeck => Zone == "DECK";
    public bool IsSecret => Zone == "SECRET" && (Has("SECRET") || Has("QUEST") || Has("SIGIL") || Has("OBJECTIVE"));
    public bool IsCreated => Has("CREATOR") || Has("CREATOR_DBID");
    public string KnownCardId => !string.IsNullOrEmpty(CardId) ? CardId : LastKnownCardId ?? "";

    public void SetTag(string tag, string value, int currentTurn)
    {
        if (tag == "ZONE")
        {
            InitialZone ??= value;
            if (value == "HAND" && Zone != "HAND") TurnEnteredHand = currentTurn;
        }
        Tags[tag] = value;
    }

    public override string ToString() => $"#{Id} {KnownCardId} {Zone}";
}

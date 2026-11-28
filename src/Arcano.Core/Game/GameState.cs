namespace Arcano.Core.Game;

public sealed record GameOption(int Index, string Type, int EntityId, string Error, List<(int EntityId, string Error)> Targets)
{
    public bool Available => Error == "NONE";
}

public sealed record PlayedCard(int Turn, int EntityId, int PlayerId);

/// <summary>The current match as rebuilt from Power.log.</summary>
public sealed class GameState
{
    public Dictionary<int, Entity> Entities { get; } = new();
    public int GameEntityId { get; set; } = 1;
    /// <summary>PlayerID (1 or 2) → player entity id.</summary>
    public Dictionary<int, int> PlayerEntityByPlayerId { get; } = new();
    public Dictionary<int, string> PlayerNames { get; } = new();
    public int LocalPlayerId { get; set; }
    public string GameType { get; set; } = "";
    public string FormatType { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;
    public List<GameOption> Options { get; } = new();
    /// <summary>Changes counter when the options were printed; options are fresh while it matches <see cref="Version"/>.</summary>
    public int OptionsVersion { get; set; } = -1;
    public int Version { get; set; }
    public List<PlayedCard> Plays { get; } = new();
    /// <summary>Which triggers each opponent Secret has already survived.</summary>
    public SecretTracker SecretInfo { get; } = new();

    public Entity? Get(int id) => Entities.TryGetValue(id, out var e) ? e : null;
    public Entity GameEntity => Get(GameEntityId) ?? new Entity(GameEntityId);
    public int Turn => GameEntity.GetInt("TURN");
    public bool IsOver => GameEntity.GetStr("STATE") == "COMPLETE";
    public bool IsMulligan => GameEntity.GetStr("STEP") is "BEGIN_MULLIGAN" or "";
    public int OpponentPlayerId => LocalPlayerId == 0 ? 0 : 3 - LocalPlayerId;
    public bool IsBattlegrounds => GameType.Contains("BATTLEGROUNDS", StringComparison.OrdinalIgnoreCase);
    public bool IsMercenaries => GameType.Contains("MERCENARIES", StringComparison.OrdinalIgnoreCase);
    public bool IsSupported => !IsBattlegrounds && !IsMercenaries;

    public PlayerView Me => new(this, LocalPlayerId);
    public PlayerView Opponent => new(this, OpponentPlayerId);

    /// <summary>Options are only valid while nothing else happened since they were printed.</summary>
    public bool OptionsFresh => OptionsVersion == Version && Me.IsCurrentPlayer;

    /// <summary>Player's turn number ("Turn 3") rather than the game's half-turn counter.</summary>
    public int PlayerTurn => (Turn + 1) / 2;
}

/// <summary>Convenience reads for one side of the board.</summary>
public readonly struct PlayerView
{
    readonly GameState _g;
    public int PlayerId { get; }
    public PlayerView(GameState g, int playerId) { _g = g; PlayerId = playerId; }

    public Entity? PlayerEntity => _g.PlayerEntityByPlayerId.TryGetValue(PlayerId, out var id) ? _g.Get(id) : null;
    public string Name => _g.PlayerNames.TryGetValue(PlayerId, out var n) ? n : "";
    IEnumerable<Entity> Mine
    {
        get { var pid = PlayerId; return _g.Entities.Values.Where(e => e.Controller == pid); }
    }

    public Entity? Hero
    {
        get
        {
            var pe = PlayerEntity;
            var heroId = pe?.GetInt("HERO_ENTITY") ?? 0;
            var h = heroId != 0 ? _g.Get(heroId) : null;
            if (h != null && h.InPlay) return h;
            return Mine.FirstOrDefault(e => e.IsHero && e.InPlay);
        }
    }

    public Entity? HeroPower => Mine.FirstOrDefault(e => e.IsHeroPower && e.InPlay);
    public Entity? Weapon => Mine.FirstOrDefault(e => e.IsWeapon && e.InPlay);
    public List<Entity> Board => Mine.Where(e => e.InPlay && (e.IsMinion || e.IsLocation)).OrderBy(e => e.ZonePosition).ToList();
    public List<Entity> Minions => Mine.Where(e => e.InPlay && e.IsMinion).OrderBy(e => e.ZonePosition).ToList();
    public List<Entity> Hand => Mine.Where(e => e.InHand).OrderBy(e => e.ZonePosition).ToList();
    public List<Entity> Deck => Mine.Where(e => e.InDeck).ToList();
    public List<Entity> Secrets => Mine.Where(e => e.Zone == "SECRET").ToList();
    public List<Entity> Graveyard => Mine.Where(e => e.Zone == "GRAVEYARD").ToList();
    public IEnumerable<Entity> All => Mine;

    public bool IsCurrentPlayer => PlayerEntity?.Has("CURRENT_PLAYER") ?? false;

    /// <summary>Mana you can still spend this turn.</summary>
    public int AvailableMana
    {
        get
        {
            var p = PlayerEntity;
            if (p == null) return 0;
            return Math.Max(0, p["RESOURCES"] + p["TEMP_RESOURCES"] - p["RESOURCES_USED"] - p["OVERLOAD_LOCKED"]);
        }
    }

    public int MaxMana => PlayerEntity?["RESOURCES"] ?? 0;

    public int EffectiveHealth
    {
        get { var h = Hero; return h == null ? 0 : h.Health + h.Armor; }
    }

    public int SpellDamage => Mine.Where(e => e.InPlay && (e.IsMinion || e.IsHero || e.IsWeapon)).Sum(e => e["SPELLPOWER"]);

    public string HeroClass(Cards.CardDatabase db)
    {
        // The hero may already be in the graveyard when the game ends: read it by id, and prefer its CLASS tag
        // (cosmetic hero portraits can be NEUTRAL cards).
        var heroId = PlayerEntity?.GetInt("HERO_ENTITY") ?? 0;
        var h = (heroId != 0 ? _g.Get(heroId) : null) ?? Hero
                ?? Mine.LastOrDefault(e => e.IsHero);
        if (h == null) return "";
        var tag = h.GetStr("CLASS");
        if (tag.Length > 0 && tag != "NEUTRAL" && !int.TryParse(tag, out _)) return tag;
        var c = db.Get(h.KnownCardId)?.CardClass ?? "";
        return c == "NEUTRAL" ? "" : c;
    }
}

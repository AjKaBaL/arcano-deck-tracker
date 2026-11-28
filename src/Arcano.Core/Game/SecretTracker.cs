using System.Text.RegularExpressions;
using Arcano.Core.Cards;

namespace Arcano.Core.Game;

/// <summary>Things you do on your turn that would set off an opponent's Secret.</summary>
[Flags]
public enum SecretTrigger
{
    None = 0,
    MinionPlayed = 1,
    SpellCast = 2,
    HeroPower = 4,
    HeroAttacked = 8,        // anything attacks the enemy hero
    MinionAttacksHero = 16,  // a minion attacks the enemy hero
    MinionAttacked = 32,     // an enemy minion is attacked
    EnemyMinionAttacks = 64, // one of your minions attacks anything
    AnyAttack = 128,         // anything of yours attacks anything
    FriendlyMinionDies = 256, // one of THEIR minions dies
}

/// <summary>
/// Reads which action sets off a Secret from its English text. Secrets with conditions we can't check
/// ("three cards in a turn", "fatal damage", "when your turn starts"…) get <see cref="SecretTrigger.None"/> and are never ruled out.
/// </summary>
public static partial class SecretTriggers
{
    static readonly Dictionary<string, SecretTrigger> Cache = new(StringComparer.Ordinal);

    public static SecretTrigger Of(CardInfo card)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(card.Id, out var t)) return t;
            return Cache[card.Id] = Classify(card.TextEn);
        }
    }

    public static SecretTrigger Classify(string textEn)
    {
        var t = Regex.Replace(CardText.Clean(textEn), @"\s+", " ").ToLowerInvariant();
        var m = Regex.Match(t, @"secret:\s*([^.]*)");
        var trigger = m.Success ? m.Groups[1].Value : t;
        // Conditions we can't evaluate: leave these secrets alone.
        if (Regex.IsMatch(trigger, @"three cards|at least \d|second card|deals \d or more|fatal|turn starts|turn ends|end of|spends all|no mana|didn't take|on the turn|the turn after|on a minion"))
            return SecretTrigger.None;
        if (Regex.IsMatch(trigger, @"opponent plays a minion|enemy plays a minion")) return SecretTrigger.MinionPlayed;
        if (Regex.IsMatch(trigger, @"(opponent|enemy) casts a spell")) return SecretTrigger.SpellCast;
        if (Regex.IsMatch(trigger, @"hero power is used|uses (their|a) hero power")) return SecretTrigger.HeroPower;
        if (Regex.IsMatch(trigger, @"(a|an enemy) minion attacks your hero")) return SecretTrigger.MinionAttacksHero;
        if (Regex.IsMatch(trigger, @"your hero is attacked|attacks your hero")) return SecretTrigger.HeroAttacked;
        if (Regex.IsMatch(trigger, @"(one of your|a friendly) minions? is attacked")) return SecretTrigger.MinionAttacked;
        if (Regex.IsMatch(trigger, @"an enemy minion attacks")) return SecretTrigger.EnemyMinionAttacks;
        if (Regex.IsMatch(trigger, @"an enemy attacks|a character attacks")) return SecretTrigger.AnyAttack;
        if (Regex.IsMatch(trigger, @"(a friendly minion|one of your minions) dies")) return SecretTrigger.FriendlyMinionDies;
        return SecretTrigger.None;
    }
}

/// <summary>Per secret in play: which triggers already happened without setting it off.</summary>
public sealed class SecretTracker
{
    /// <summary>Secret entity id → triggers that happened while it stayed hidden.</summary>
    public Dictionary<int, SecretTrigger> RuledOut { get; } = new();

    sealed class Pending
    {
        public SecretTrigger Triggers;
        public List<int> Secrets = [];
        public bool IsDeaths;
        public bool SawDeath;
    }

    readonly Stack<Pending?> _open = new();

    /// <summary>Called for every BLOCK_START. Only actions by the local player while the opponent has secrets matter.</summary>
    public void BlockStarted(GameState g, string type, Entity? source, Entity? target)
    {
        Pending? p = null;
        var secrets = g.Opponent.Secrets.Where(s => s.Has("SECRET")).Select(s => s.Id).ToList();
        if (secrets.Count > 0 && g.LocalPlayerId != 0 && g.Me.IsCurrentPlayer && _open.Count == 0)
        {
            var trig = SecretTrigger.None;
            if (type == "PLAY" && source != null && source.Controller == g.LocalPlayerId)
            {
                if (source.IsMinion) trig = SecretTrigger.MinionPlayed;
                else if (source.IsSpell) trig = SecretTrigger.SpellCast;
                else if (source.IsHeroPower) trig = SecretTrigger.HeroPower;
            }
            else if (type == "ATTACK" && source != null && source.Controller == g.LocalPlayerId && target != null)
            {
                trig = SecretTrigger.AnyAttack;
                if (source.IsMinion) trig |= SecretTrigger.EnemyMinionAttacks;
                if (target.IsHero) trig |= SecretTrigger.HeroAttacked | (source.IsMinion ? SecretTrigger.MinionAttacksHero : 0);
                else if (target.IsMinion) trig |= SecretTrigger.MinionAttacked;
            }
            if (trig != SecretTrigger.None) p = new Pending { Triggers = trig, Secrets = secrets };
            else if (type == "DEATHS") p = new Pending { IsDeaths = true, Secrets = secrets };
        }
        _open.Push(p);
    }

    /// <summary>An opponent minion left play during the current outermost block.</summary>
    public void MinionDied() { foreach (var p in _open) if (p is { IsDeaths: true }) p.SawDeath = true; }

    public void BlockEnded(GameState g)
    {
        if (_open.Count == 0) return;
        var p = _open.Pop();
        if (p == null) return;
        var trig = p.IsDeaths ? (p.SawDeath ? SecretTrigger.FriendlyMinionDies : SecretTrigger.None) : p.Triggers;
        if (trig == SecretTrigger.None) return;
        // If any secret went off, we can't tell which ones stayed quiet for this reason: only rule out when none did.
        bool anyFired = p.Secrets.Any(id => g.Get(id)?.Zone != "SECRET");
        if (anyFired) return;
        foreach (var id in p.Secrets) RuledOut[id] = RuledOut.GetValueOrDefault(id) | trig;
    }

    public void Reset() { RuledOut.Clear(); _open.Clear(); }

    /// <summary>Secrets this hidden secret can still be.</summary>
    public static List<CardInfo> Candidates(GameState g, Entity secret, CardDatabase db, SecretTrigger ruledOut)
    {
        var cls = secret.GetStr("CLASS");
        if (cls.Length == 0 || int.TryParse(cls, out _)) cls = g.Opponent.HeroClass(db);
        // Secrets already shown by the opponent's other active secrets can't be duplicated.
        var activeKnown = g.Opponent.Secrets.Where(s => s.Id != secret.Id).Select(s => s.KnownCardId).Where(id => id.Length > 0).ToHashSet();
        bool boardFull = g.Opponent.Minions.Count >= 7;
        return db.All.Where(c => c.Collectible && c.IsSecret && c.CardClass == cls && !activeKnown.Contains(c.Id))
            .Where(c =>
            {
                var t = SecretTriggers.Of(c);
                if (t == SecretTrigger.None || (t & ruledOut) == 0) return true;
                // A secret that summons can't go off with a full board: that miss proves nothing.
                return boardFull && c.TextEn.Contains("summon", StringComparison.OrdinalIgnoreCase);
            })
            .GroupBy(c => c.Name).Select(gr => gr.First())
            .OrderBy(c => c.Cost).ThenBy(c => c.Name).ToList();
    }
}

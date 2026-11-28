using System.Text.RegularExpressions;
using Arcano.Core.Cards;

namespace Arcano.Core.Analysis;

/// <summary>What a card can do for damage, read from its English text.</summary>
public sealed record CardEffect
{
    /// <summary>Damage that can only hit the enemy hero (or every enemy), e.g. "to the enemy hero", "to all enemies".</summary>
    public int Face { get; init; }
    /// <summary>Damage to any one character (e.g. Fireball): face or a minion.</summary>
    public int Any { get; init; }
    /// <summary>Damage to a single minion only.</summary>
    public int MinionOnly { get; init; }
    /// <summary>Damage to every enemy minion.</summary>
    public int AoeMinions { get; init; }
    /// <summary>Random damage split among enemies: all of it reaches the face only when the enemy board is empty.</summary>
    public int RandomSplit { get; init; }
    /// <summary>Hero attack gained this turn.</summary>
    public int HeroAttack { get; init; }
    /// <summary>Weapon equipped (attack) by the card, e.g. a hero power dagger.</summary>
    public int WeaponAttack { get; init; }
    /// <summary>Attack of a minion with Charge summoned by the card (other than itself).</summary>
    public int SummonCharge { get; init; }
    /// <summary>True when the "$" numbers grow with Spell Damage (spells only).</summary>
    public bool SpellDamageApplies { get; init; }
    public bool IsDamage => Face + Any + MinionOnly + AoeMinions + RandomSplit + HeroAttack + WeaponAttack + SummonCharge > 0;
}

public static partial class CardEffects
{
    static readonly Dictionary<string, CardEffect> Cache = new(StringComparer.Ordinal);

    [GeneratedRegex(@"deal \$?(\d+) damage(?: to)?([^.;]*)")] private static partial Regex DealRx();
    [GeneratedRegex(@"\$?(\d+) damage randomly split|deal \$?(\d+) damage randomly split|split among (?:all )?enem")] private static partial Regex SplitRx();
    [GeneratedRegex(@"(?:give your hero|your hero gains|gain) \+(\d+) attack")] private static partial Regex HeroAtkRx();
    [GeneratedRegex(@"equip an? (\d+)/(\d+)")] private static partial Regex EquipRx();
    [GeneratedRegex(@"summon an? (\d+)/(\d+)[^.]*with charge")] private static partial Regex SummonChargeRx();

    public static CardEffect Get(CardInfo? card)
    {
        if (card == null) return new CardEffect();
        lock (Cache)
        {
            if (Cache.TryGetValue(card.Id, out var e)) return e;
            e = Parse(card);
            Cache[card.Id] = e;
            return e;
        }
    }

    public static void ClearCache() { lock (Cache) Cache.Clear(); }

    public static CardEffect Parse(CardInfo card)
    {
        var raw = card.TextEn ?? "";
        var t = Regex.Replace(raw.Replace("[x]", "").Replace("\n", " "), "<[^>]+>", "").ToLowerInvariant();
        t = Regex.Replace(t, @"\s+", " ");
        // Ignore conditional/extra clauses we cannot evaluate (e.g. "Combo:", "Overload" text is fine).
        int face = 0, any = 0, minion = 0, aoe = 0, split = 0;

        var sm = SplitRx().Match(t);
        if (sm.Success)
        {
            var num = Regex.Match(t, @"\$?(\d+) damage randomly split");
            if (num.Success) split = int.Parse(num.Groups[1].Value);
            else { var n2 = Regex.Match(t, @"deal \$?(\d+) damage"); if (n2.Success) split = int.Parse(n2.Groups[1].Value); }
        }
        else
        {
            foreach (Match m in DealRx().Matches(t))
            {
                var dmg = int.Parse(m.Groups[1].Value);
                var target = m.Groups[2].Value.Trim();
                // Text inside a "when/after/whenever" trigger is not something you control this turn.
                var before = t[..m.Index];
                if (Regex.IsMatch(before, @"(after|whenever|when|at the end|at the start|deathrattle:)[^.]*$")) continue;
                if (target.Length == 0 || target.StartsWith("a character") || target.StartsWith("an enemy character")
                    || (target.StartsWith("an enemy") && !target.StartsWith("an enemy minion")) || target.StartsWith("any character"))
                    any = Math.Max(any, dmg);
                else if (target.StartsWith("the enemy hero") || target.StartsWith("your opponent") || target.StartsWith("all enemies")
                         || target.StartsWith("all characters") || target.StartsWith("each enemy") || target.StartsWith("both heroes")
                         || target.StartsWith("each hero") || target.StartsWith("the enemy hero and"))
                {
                    face += dmg;
                    if (target.StartsWith("all enemies") || target.StartsWith("all characters")) aoe = Math.Max(aoe, dmg);
                }
                else if (target.StartsWith("all enemy minions") || target.StartsWith("all minions") || target.StartsWith("all other minions")
                         || target.StartsWith("enemy minions"))
                    aoe = Math.Max(aoe, dmg);
                else if (target.StartsWith("a minion") || target.StartsWith("an enemy minion") || target.StartsWith("a random enemy minion")
                         || target.StartsWith("minions") || target.StartsWith("two") || target.StartsWith("a damaged"))
                    minion = Math.Max(minion, dmg);
                else if (target.StartsWith("a random enemy") || target.StartsWith("random enem"))
                    split += dmg;
                // "to your hero", "to adjacent", etc.: no face value.
            }
        }

        var heroAtk = 0;
        var ha = HeroAtkRx().Match(t);
        if (ha.Success && (t.Contains("your hero") || card.Type == "HERO_POWER" || card.IsSpell)) heroAtk = int.Parse(ha.Groups[1].Value);
        else if ((card.Type == "HERO_POWER" || card.IsSpell) && !Regex.IsMatch(t, @"minion|character"))
        {
            var plain = Regex.Match(t, @"\+(\d+) attack this turn");
            if (plain.Success) heroAtk = int.Parse(plain.Groups[1].Value);
        }
        var weapon = 0;
        var eq = EquipRx().Match(t);
        if (eq.Success) weapon = int.Parse(eq.Groups[1].Value);
        var charge = 0;
        var sc = SummonChargeRx().Match(t);
        if (sc.Success) charge = int.Parse(sc.Groups[1].Value);

        // Minion battlecries count; other minion text (auras, triggers) was filtered above.
        if (card.IsMinion && !t.Contains("battlecry")) { face = any = minion = split = 0; }
        if (card.IsWeapon) { face = any = minion = split = 0; }

        return new CardEffect
        {
            Face = face, Any = any, MinionOnly = minion, AoeMinions = aoe, RandomSplit = split,
            HeroAttack = heroAtk, WeaponAttack = weapon, SummonCharge = charge,
            SpellDamageApplies = card.IsSpell && raw.Contains('$'),
        };
    }
}

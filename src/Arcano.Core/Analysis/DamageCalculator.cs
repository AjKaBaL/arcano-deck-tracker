using Arcano.Core.Cards;
using Arcano.Core.Game;

namespace Arcano.Core.Analysis;

public sealed record DamageReport
{
    /// <summary>Damage you can surely deal to the enemy hero with what you have now.</summary>
    public int Guaranteed { get; init; }
    /// <summary>Upper bound including random effects.</summary>
    public int Potential { get; init; }
    public int OpponentHealth { get; init; }
    public bool IsLethal => OpponentHealth > 0 && Guaranteed >= OpponentHealth && !OpponentImmune;
    public bool MaybeLethal => !IsLethal && OpponentHealth > 0 && Potential >= OpponentHealth && !OpponentImmune;
    public bool OpponentImmune { get; init; }
    public int OpponentSecrets { get; init; }
    public bool TauntsBlock { get; init; }
    public int BoardDamage { get; init; }
    public int HandDamage { get; init; }
    public int ManaUsed { get; init; }
    public int ManaAvailable { get; init; }
    /// <summary>The order of plays that reaches the figure above.</summary>
    public List<string> Steps { get; init; } = [];
    /// <summary>True when computed for your next turn (it's the opponent's turn now).</summary>
    public bool ForNextTurn { get; init; }

    /// <summary>What the opponent's board can hit you for on their turn.</summary>
    public int OpponentThreat { get; init; }
    public int MyHealth { get; init; }
    public bool InDanger => MyHealth > 0 && OpponentThreat >= MyHealth;
}

/// <summary>
/// Counts the damage you can deal to the enemy hero this turn: minions and hero that can still attack (from the
/// game's own list of valid moves when it is fresh), Charge minions, burn spells and weapons in hand, and the hero
/// power, choosing the best set of cards for your mana and clearing Taunts first.
/// </summary>
public static class DamageCalculator
{
    sealed record Unit(string Name, int Attack, bool CanHitFace, bool Poisonous, int BoardPart = -1)
    {
        /// <summary>Part of the attack that was already on the board (the rest comes from cards in hand).</summary>
        public int FromBoard => BoardPart < 0 ? Attack : BoardPart;
    }
    sealed record Item(Entity Entity, string Name, int Cost, CardEffect Effect, bool IsChargeMinion, int MinionAttack, int Attacks, bool IsWeapon, bool IsCoin)
    {
        /// <summary>Rush minion from hand: can attack a minion this turn (clears Taunts) but not the hero.</summary>
        public bool IsRushMinion { get; init; }
        /// <summary>Locked in hand until another card is played first.</summary>
        public bool NeedsOtherCardFirst { get; init; }
    }

    public static DamageReport Compute(GameState g, CardDatabase db)
    {
        var me = g.Me; var opp = g.Opponent;
        var oppHero = opp.Hero; var myHero = me.Hero;
        if (g.LocalPlayerId == 0 || oppHero == null || myHero == null) return new DamageReport();

        bool myTurn = me.IsCurrentPlayer;
        var oppHp = oppHero.Health + oppHero.Armor;
        var taunts = opp.Minions.Where(m => m.Has("TAUNT") && !m.Has("STEALTH") && !m.Has("DORMANT") && !m.Has("UNTOUCHABLE")).ToList();
        // The game keeps the total Spell Damage on the player; fall back to adding up the board.
        int spellDamage = Math.Max(me.SpellDamage, me.PlayerEntity?["CURRENT_SPELLPOWER_BASE"] ?? 0);
        bool heroSpellProof = oppHero.Has("ELUSIVE") || oppHero.Has("CANT_BE_TARGETED_BY_SPELLS");
        bool oppHasMinions = opp.Minions.Any(m => !m.Has("DORMANT") && !m.Has("UNTOUCHABLE"));

        // --- Attackers already on the board ---------------------------------------------------------------
        var units = new List<Unit>();
        var optionsByEntity = g.OptionsFresh ? g.Options.Where(o => o.Available).GroupBy(o => o.EntityId).ToDictionary(x => x.Key, x => x.First()) : null;
        foreach (var m in me.Minions)
        {
            int left = AttacksLeft(m, myTurn);
            if (left <= 0) continue;
            bool canAttackNow;
            bool face = !m.Has("CANNOT_ATTACK_HEROES") && !(m.Has("RUSH") && !m.Has("CHARGE") && m["NUM_TURNS_IN_PLAY"] == 0 && myTurn);
            if (optionsByEntity != null)
            {
                canAttackNow = optionsByEntity.TryGetValue(m.Id, out var opt);
                if (canAttackNow && opt!.Targets.Count > 0)
                    face = opt.Targets.Any(t => t.EntityId == oppHero.Id && t.Error == "NONE") || (taunts.Count > 0 && face);
            }
            else canAttackNow = !myTurn || !(m.Has("EXHAUSTED") && m["NUM_ATTACKS_THIS_TURN"] == 0);
            if (!myTurn) face = !m.Has("CANNOT_ATTACK_HEROES");
            if (!canAttackNow) continue;
            for (int i = 0; i < left; i++) units.Add(new Unit(Name(m, db), m.Attack, face, m.Has("POISONOUS")));
        }

        // --- Mana and hand ------------------------------------------------------------------------------
        int mana = myTurn ? me.AvailableMana : NextTurnMana(me);
        var items = new List<Item>();
        int coins = 0;
        // Cheapest other card that could be played to unlock a "locked until you play another card" card.
        (string Name, int Cost)? unlocker = null;
        foreach (var e in me.Hand)
        {
            var card = db.Get(e.CardId);
            if (card == null) continue;
            if (e.CardId.Contains("COIN", StringComparison.Ordinal)) { coins++; unlocker = (card.Name, 0); continue; }
            var lockKind = CardLocks.Kind(g, e, db);
            if (lockKind == LockKind.Other) continue;
            bool gameAllows = optionsByEntity == null || !myTurn || optionsByEntity.ContainsKey(e.Id);
            if (lockKind == LockKind.None)
            {
                if (!gameAllows && e.Cost <= mana) continue; // game says unplayable
                if (unlocker == null || e.Cost < unlocker.Value.Cost) unlocker = (card.Name, Math.Max(0, e.Cost));
            }
            var eff = CardEffects.Get(card);
            bool charge = card.IsMinion && (e.Has("CHARGE") || card.Has("CHARGE"));
            bool rush = card.IsMinion && !charge && (e.Has("RUSH") || card.Has("RUSH"));
            bool weapon = card.IsWeapon;
            if (!eff.IsDamage && !charge && !rush && !weapon) continue;
            var atk = e.Attack != 0 ? e.Attack : card.Attack ?? 0;
            var attacks = (e.Has("WINDFURY") || card.Has("WINDFURY")) ? 2 : 1;
            items.Add(new Item(e, card.Name, e.Cost, eff, charge, atk, attacks, weapon, false)
            {
                IsRushMinion = rush,
                NeedsOtherCardFirst = lockKind == LockKind.AfterAnotherCard,
            });
        }
        mana += coins;
        var hp = me.HeroPower;
        if (hp != null && !hp.Has("EXHAUSTED") || (hp != null && !myTurn))
        {
            var card = db.Get(hp!.CardId);
            var eff = CardEffects.Get(card);
            if (eff.IsDamage && (optionsByEntity == null || !myTurn || optionsByEntity.ContainsKey(hp.Id) || hp.Cost > mana))
                items.Add(new Item(hp, card?.Name ?? "Poder Heroico", hp.Cost, eff, false, 0, 1, false, false));
        }
        if (items.Count > 12) items = items.OrderByDescending(i => Value(i, spellDamage)).Take(12).ToList();

        // --- Hero -------------------------------------------------------------------------------------
        var weaponNow = me.Weapon;
        int heroBaseAtk = myTurn ? myHero.Attack : (weaponNow?.Attack ?? 0);
        bool heroWindfury = myHero.Has("WINDFURY") || (weaponNow?.Has("WINDFURY") ?? false);
        int heroAttacksLeft = myHero.Has("FROZEN") && myTurn ? 0 : (heroWindfury ? 2 : 1) - (myTurn ? myHero["NUM_ATTACKS_THIS_TURN"] : 0);
        if (myHero.Has("CANT_ATTACK")) heroAttacksLeft = 0;

        int freeSlots = 7 - me.Board.Count;
        var best = new Plan(0, 0, 0, 0, [], true);
        int n = items.Count;
        for (int mask = 0; mask < (1 << n); mask++)
        {
            int cost = 0, slots = 0, lockedCount = 0, freeCount = 0;
            bool ok = true;
            for (int i = 0; i < n && ok; i++)
                if ((mask & (1 << i)) != 0)
                {
                    cost += Math.Max(0, items[i].Cost);
                    if (items[i].IsChargeMinion || items[i].IsRushMinion || items[i].Effect.SummonCharge > 0) slots++;
                    if (items[i].NeedsOtherCardFirst) lockedCount++; else freeCount++;
                    ok = cost <= mana && slots <= freeSlots;
                }
            if (!ok) continue;
            // A locked card needs some other card played first; if the plan has none, add the cheapest one.
            string? unlockStep = null;
            if (lockedCount > 0 && freeCount == 0)
            {
                if (unlocker == null || cost + unlocker.Value.Cost > mana) continue;
                cost += unlocker.Value.Cost;
                unlockStep = $"Jogue {unlocker.Value.Name} primeiro para destravar a carta presa";
            }
            var plan = Evaluate(items, mask, units, taunts, spellDamage, oppHasMinions, heroBaseAtk, heroAttacksLeft, heroWindfury, myHero, heroSpellProof, db);
            if (unlockStep != null) plan.Steps.Insert(0, unlockStep);
            else if (lockedCount > 0) plan.Steps.Insert(0, "Jogue as cartas livres antes das travadas (elas destravam depois)");
            plan = plan with { Cost = cost };
            if (plan.Guaranteed > best.Guaranteed || (plan.Guaranteed == best.Guaranteed && (plan.Potential > best.Potential
                || (plan.Potential == best.Potential && plan.Cost < best.Cost))))
                best = plan;
        }

        var steps = new List<string>();
        if (coins > 0 && best.Cost > (myTurn ? me.AvailableMana : NextTurnMana(me))) steps.Add("Use A Moeda (+1 de mana)");
        steps.AddRange(best.Steps);

        return new DamageReport
        {
            Guaranteed = best.Guaranteed,
            Potential = best.Potential,
            OpponentHealth = oppHp,
            OpponentImmune = oppHero.Has("IMMUNE"),
            OpponentSecrets = opp.Secrets.Count,
            TauntsBlock = best.TauntsBlock,
            BoardDamage = best.Board,
            HandDamage = best.Guaranteed - best.Board,
            ManaUsed = best.Cost,
            ManaAvailable = mana,
            Steps = steps,
            ForNextTurn = !myTurn,
            OpponentThreat = Threat(g, opp, me, !myTurn),
            MyHealth = myHero.Health + myHero.Armor,
        };
    }

    sealed record Plan(int Guaranteed, int Potential, int Board, int Cost, List<string> Steps, bool TauntsBlock);
    sealed record TauntState(Entity Entity, int Hp, bool Shield, bool Reborn, bool SpellProof, bool Immune);

    static Plan Evaluate(List<Item> items, int mask, List<Unit> boardUnits, List<Entity> taunts, int spellDamage, bool oppHasMinions,
        int heroBaseAtk, int heroAttacksLeft, bool heroWindfury, Entity myHero, bool heroSpellProof, CardDatabase db)
    {
        var steps = new List<string>();
        var units = new List<Unit>(boardUnits);
        int direct = 0, random = 0, heroBonus = 0;
        int? newWeapon = null; bool newWeaponWindfury = false;
        var removal = new List<(string Name, int Dmg)>();
        int aoe = 0;
        for (int i = 0; i < items.Count; i++)
        {
            if ((mask & (1 << i)) == 0) continue;
            var it = items[i];
            var e = it.Effect;
            int sp = e.SpellDamageApplies ? spellDamage : 0;
            if (it.IsChargeMinion)
            {
                for (int k = 0; k < it.Attacks; k++) units.Add(new Unit(it.Name, it.MinionAttack, true, it.Entity.Has("POISONOUS"), 0));
                steps.Add($"Jogue {it.Name} (Investida, {it.MinionAttack} de ataque)");
            }
            if (it.IsRushMinion)
            {
                for (int k = 0; k < it.Attacks; k++) units.Add(new Unit(it.Name, it.MinionAttack, false, it.Entity.Has("POISONOUS"), 0));
                steps.Add($"Jogue {it.Name} (Avanço: ataca um lacaio)");
            }
            if (it.IsWeapon)
            {
                newWeapon = it.MinionAttack; newWeaponWindfury = it.Attacks > 1;
                steps.Add($"Equipe {it.Name} ({it.MinionAttack} de ataque)");
            }
            if (e.WeaponAttack > 0) { newWeapon = Math.Max(newWeapon ?? 0, e.WeaponAttack); steps.Add($"Use {it.Name} (arma {e.WeaponAttack})"); }
            if (e.SummonCharge > 0) { units.Add(new Unit(it.Name, e.SummonCharge, true, false, 0)); steps.Add($"Use {it.Name} (lacaio com Investida)"); }
            if (e.HeroAttack > 0) { heroBonus += e.HeroAttack; if (e.Face + e.Any + e.MinionOnly == 0) steps.Add($"Use {it.Name} (+{e.HeroAttack} de ataque no herói)"); }
            if (e.Face > 0) { direct += e.Face + sp; steps.Add($"Use {it.Name} → {e.Face + sp} no rosto"); }
            if (e.Any > 0) { removal.Add((it.Name, e.Any + sp)); }
            if (e.MinionOnly > 0) removal.Add((it.Name + " (só lacaio)", -(e.MinionOnly + sp)));
            if (e.AoeMinions > 0) aoe = Math.Max(aoe, e.AoeMinions + sp);
            if (e.RandomSplit > 0)
            {
                if (oppHasMinions) { random += e.RandomSplit + sp; steps.Add($"Use {it.Name} → até {e.RandomSplit + sp} (aleatório)"); }
                else { direct += e.RandomSplit + sp; steps.Add($"Use {it.Name} → {e.RandomSplit + sp} no rosto (campo inimigo vazio)"); }
            }
        }

        // Hero attacks.
        int heroAtk = (newWeapon ?? heroBaseAtk) + heroBonus;
        int heroAttacks = heroAttacksLeft;
        if (newWeapon != null && newWeaponWindfury && !heroWindfury) heroAttacks += 1;
        if (myHero.Has("FROZEN")) heroAttacks = 0;
        if (heroAtk > 0) for (int k = 0; k < heroAttacks; k++) units.Add(new Unit("Herói", heroAtk, true, false, newWeapon == null ? Math.Min(heroAtk, heroBaseAtk) : 0));

        // Clear taunts: area damage first, then attackers (rush/minion-only first, smallest that kills), then spells.
        // Reborn taunts come back once with 1 Health; Elusive ones can't be hit by spells; Immune ones can't be cleared.
        var queue = new List<TauntState>();
        foreach (var t in taunts)
        {
            var st = new TauntState(t, t.Health, t.Has("DIVINE_SHIELD"), t.Has("REBORN"),
                t.Has("ELUSIVE") || t.Has("CANT_BE_TARGETED_BY_SPELLS"), t.Has("IMMUNE"));
            if (aoe > 0 && !st.Immune)
            {
                if (st.Shield) st = st with { Shield = false };
                else if (st.Hp - aoe <= 0) st = st.Reborn ? st with { Hp = 1, Reborn = false } : st with { Hp = 0 };
                else st = st with { Hp = st.Hp - aoe };
            }
            if (st.Hp > 0) queue.Add(st);
        }
        var pool = units.OrderBy(u => u.CanHitFace ? 1 : 0).ThenBy(u => u.Attack).ToList();
        bool blocked = false;
        queue = queue.OrderByDescending(r => r.Hp).ToList();
        for (int qi = 0; qi < queue.Count && !blocked; qi++)
        {
            var t = queue[qi];
            if (t.Immune) { blocked = true; steps.Add($"{Name(t.Entity, db)} está Imune e bloqueia os ataques"); break; }
            int need = t.Hp;
            if (t.Shield)
            {
                var pop = pool.Where(u => u.Attack > 0).OrderBy(u => u.CanHitFace ? 1 : 0).ThenBy(u => u.Attack).FirstOrDefault();
                if (pop == null) { blocked = true; break; }
                pool.Remove(pop); steps.Add($"{pop.Name} remove o Escudo Divino de {Name(t.Entity, db)}");
            }
            // A Reborn taunt comes back as a 1-Health taunt after it dies.
            if (t.Reborn) queue.Insert(qi + 1, t with { Hp = 1, Shield = false, Reborn = false });
            var single = pool.Where(u => u.Attack >= need || (u.Poisonous && u.Attack > 0)).OrderBy(u => u.CanHitFace ? 1 : 0).ThenBy(u => u.Attack).FirstOrDefault();
            var spell = t.SpellProof ? default : removal.Where(r => Math.Abs(r.Dmg) >= need).OrderBy(r => Math.Abs(r.Dmg)).FirstOrDefault();
            if (single != null && (spell.Name == null || single.Attack <= Math.Abs(spell.Dmg) || !single.CanHitFace))
            {
                pool.Remove(single); steps.Add($"{single.Name} ataca o Provocar {Name(t.Entity, db)}");
                continue;
            }
            if (spell.Name != null)
            {
                removal.Remove(spell); steps.Add($"Use {spell.Name.Replace(" (só lacaio)", "")} no Provocar {Name(t.Entity, db)}");
                continue;
            }
            // Combine the biggest attackers.
            int sum = 0; var used = new List<Unit>();
            foreach (var u in pool.OrderByDescending(u => u.CanHitFace ? 0 : 1).ThenByDescending(u => u.Attack))
            {
                if (sum >= need) break;
                sum += u.Attack; used.Add(u);
            }
            if (sum < need) { blocked = true; break; }
            foreach (var u in used) pool.Remove(u);
            steps.Add($"{string.Join(" + ", used.Select(u => u.Name))} derrubam o Provocar {Name(t.Entity, db)}");
        }

        int board = 0, attacks = 0;   // board: the part already on the table; attacks: all attacks to the face
        if (!blocked)
        {
            foreach (var u in pool.Where(u => u.CanHitFace && u.Attack > 0))
            {
                attacks += u.Attack;
                board += u.FromBoard;
            }
            var attackers = pool.Where(u => u.CanHitFace && u.Attack > 0).GroupBy(u => u.Name)
                .Select(gr => gr.Count() > 1 ? $"{gr.Key} ×{gr.Count()} ({gr.Sum(x => x.Attack)})" : $"{gr.Key} ({gr.First().Attack})");
            if (attacks > 0) steps.Add("Ataque o herói com: " + string.Join(", ", attackers));
        }
        // Targeted spells can't hit a hero that can't be targeted by spells.
        int faceSpells = heroSpellProof ? 0 : removal.Where(r => r.Dmg > 0).Sum(r => r.Dmg);
        if (!heroSpellProof) foreach (var r in removal.Where(r => r.Dmg > 0)) steps.Add($"Use {r.Name} → {r.Dmg} no rosto");
        int guaranteed = attacks + direct + faceSpells;
        return new Plan(guaranteed, guaranteed + random, board, 0, steps, blocked);
    }

    static int AttacksLeft(Entity m, bool myTurn)
    {
        if (m.Attack <= 0 || m.Has("CANT_ATTACK") || m.Has("DORMANT") || m.Has("UNTOUCHABLE")) return 0;
        if (m.Has("FROZEN") && myTurn) return 0;
        int max = m["WINDFURY"] switch { 0 => 1, 1 => 2, >= 3 => 4, _ => 2 };
        if (m.Has("MEGA_WINDFURY")) max = 4;
        // Effects that grant more attacks this turn (e.g. "can attack an extra time").
        if (myTurn) max += m["EXTRA_ATTACKS_THIS_TURN"];
        return myTurn ? max - m["NUM_ATTACKS_THIS_TURN"] : max;
    }

    static int NextTurnMana(PlayerView p)
    {
        var e = p.PlayerEntity;
        if (e == null) return 0;
        return Math.Max(0, Math.Min(10, e["RESOURCES"] + 1) - e["OVERLOAD_OWED"]);
    }

    /// <summary>What the attacking side's board can hit the other hero for (Taunts of the defender ignored except as a note).</summary>
    static int Threat(GameState g, PlayerView attacker, PlayerView defender, bool attackerTurnNow)
    {
        int sum = 0;
        foreach (var m in attacker.Minions)
        {
            if (m.Attack <= 0 || m.Has("CANT_ATTACK") || m.Has("DORMANT") || m.Has("CANNOT_ATTACK_HEROES")) continue;
            int left = AttacksLeft(m, attackerTurnNow);
            if (!attackerTurnNow && m.Has("FROZEN") && m["NUM_TURNS_IN_PLAY"] > 0) left = 0;
            sum += left * m.Attack;
        }
        var w = attacker.Weapon;
        var hero = attacker.Hero;
        if (w != null && hero != null && !hero.Has("CANT_ATTACK"))
        {
            int wa = attackerTurnNow ? hero.Attack : w.Attack;
            sum += wa * (w.Has("WINDFURY") ? 2 : 1);
        }
        return sum;
    }

    static double Value(Item i, int sp) => (i.Effect.Face + i.Effect.Any + i.Effect.RandomSplit + i.Effect.HeroAttack + i.Effect.WeaponAttack
        + (i.IsChargeMinion || i.IsWeapon ? i.MinionAttack * i.Attacks : 0) + (i.Effect.SpellDamageApplies ? sp : 0)) / (double)Math.Max(1, i.Cost);

    static string Name(Entity e, CardDatabase db) => db.Get(e.KnownCardId)?.Name ?? "lacaio";
}

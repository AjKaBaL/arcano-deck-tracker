using Arcano.Core.Cards;
using Arcano.Core.Game;

namespace Arcano.Core.Analysis;

public enum SuggestionKind { Lethal, Danger, Trade, Play, HeroPower, Mulligan, Locked, Info }

public sealed record Suggestion(SuggestionKind Kind, string Title, string Detail);

/// <summary>
/// Turn advice from the visible board: lethal first, then warnings, good trades, the set of playable cards that
/// spends your mana best, and the hero power. It is a fast rule-based helper, not a full game simulator.
/// </summary>
public static class PlayAdvisor
{
    public static List<Suggestion> Advise(GameState g, CardDatabase db, DamageReport? dmg)
    {
        var list = new List<Suggestion>();
        if (g.LocalPlayerId == 0 || g.IsOver) return list;
        var me = g.Me; var opp = g.Opponent;

        if (g.IsMulligan && me.Hand.Count > 0)
        {
            list.AddRange(Mulligan(g, db));
            return list;
        }
        if (!me.IsCurrentPlayer)
        {
            if (dmg is { InDanger: true })
                list.Add(new(SuggestionKind.Danger, "O oponente pode te matar no turno dele",
                    $"O campo dele causa {dmg.OpponentThreat} de dano e você tem {dmg.MyHealth} de vida."));
            return list;
        }

        if (dmg is { IsLethal: true })
        {
            var detail = string.Join("\n", dmg.Steps.Select((s, i) => $"{i + 1}. {s}"));
            if (dmg.OpponentSecrets > 0) detail += $"\nAtenção: o oponente tem {dmg.OpponentSecrets} segredo(s) que podem atrapalhar.";
            list.Add(new(SuggestionKind.Lethal, $"LETAL: {dmg.Guaranteed} de dano contra {dmg.OpponentHealth} de vida", detail));
            return list;
        }
        if (dmg is { MaybeLethal: true })
            list.Add(new(SuggestionKind.Lethal, $"Letal possível com sorte ({dmg.Potential} de {dmg.OpponentHealth})",
                string.Join("\n", dmg.Steps.Select((s, i) => $"{i + 1}. {s}"))));

        int myHp = me.EffectiveHealth;
        int threat = dmg?.OpponentThreat ?? 0;
        if (threat >= myHp && myHp > 0)
            list.Add(new(SuggestionKind.Danger, "Perigo: o campo inimigo tem dano para te matar",
                $"{threat} de dano contra seus {myHp} de vida. Priorize remover lacaios, ganhar armadura ou colocar Provocar."));

        int mana = me.AvailableMana;
        var options = g.OptionsFresh ? g.Options.Where(o => o.Available).ToDictionary(o => o.EntityId, o => o) : null;

        // ---- Trades ----
        var enemies = opp.Minions.Where(m => !m.Has("DORMANT") && !m.Has("UNTOUCHABLE") && !m.Has("STEALTH")).ToList();
        var taunts = enemies.Where(m => m.Has("TAUNT")).ToList();
        var targetsAllowed = taunts.Count > 0 ? taunts : enemies;
        var usedTargets = new HashSet<int>();
        foreach (var a in me.Minions.OrderByDescending(m => m.Attack))
        {
            if (options != null ? !options.ContainsKey(a.Id) : (a.Has("EXHAUSTED") || a.Attack <= 0 || a.Has("FROZEN"))) continue;
            Entity? bestT = null; double bestScore = 0; string why = "";
            foreach (var t in targetsAllowed)
            {
                if (usedTargets.Contains(t.Id)) continue;
                if (options != null && options.TryGetValue(a.Id, out var o) && o.Targets.Count > 0 && !o.Targets.Any(x => x.EntityId == t.Id && x.Error == "NONE")) continue;
                bool kills = (a.Attack >= t.Health && !t.Has("DIVINE_SHIELD")) || (a.Has("POISONOUS") && !t.Has("DIVINE_SHIELD"));
                bool survives = t.Attack < a.Health || a.Has("DIVINE_SHIELD") || a.Has("IMMUNE");
                if (!kills) continue;
                double theirValue = t.Attack * 1.5 + t.Health + (t.Has("TAUNT") ? 1 : 0) + Text(t, db);
                double myValue = a.Attack * 1.5 + a.Health + Text(a, db);
                double score = survives ? theirValue + 2 : theirValue - myValue;
                if (score > bestScore)
                {
                    bestScore = score; bestT = t;
                    why = survives ? "mata e sobrevive" : "troca que vale a pena (o dele vale mais)";
                }
            }
            if (bestT != null)
            {
                usedTargets.Add(bestT.Id);
                list.Add(new(SuggestionKind.Trade, $"{N(a, db)} ataca {N(bestT, db)}", $"{a.Attack}/{a.Health} contra {bestT.Attack}/{bestT.Health}: {why}."));
            }
        }

        // ---- Cards to play: best use of mana ----
        var hand = me.Hand.Where(e => !string.IsNullOrEmpty(e.CardId)).ToList();
        int coinCount = hand.Count(h => h.CardId.Contains("COIN"));
        // Locked cards: "until you play another card" ones can be planned after a free card; others are out this turn.
        var lockKind = hand.ToDictionary(h => h.Id, h => CardLocks.Kind(g, h, db));
        var playable = hand.Where(h => !h.CardId.Contains("COIN") && lockKind[h.Id] != LockKind.Other
                                       && (lockKind[h.Id] == LockKind.AfterAnotherCard ? h.Cost <= mana + coinCount
                                           : options == null ? h.Cost <= mana + coinCount
                                           : options.ContainsKey(h.Id) || h.Cost <= mana + coinCount && h.Cost > mana))
                           .Take(12).ToList();
        int freeSlots = 7 - me.Board.Count;
        double bestVal = 0; int bestMask = 0, bestCost = 0;
        for (int mask = 1; mask < (1 << playable.Count); mask++)
        {
            int cost = 0, slots = 0, locked = 0, free = 0; double val = 0; bool ok = true;
            for (int i = 0; i < playable.Count && ok; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                var e = playable[i];
                cost += Math.Max(0, e.Cost);
                if (e.IsMinion || db.Get(e.CardId)?.IsMinion == true) slots++;
                if (lockKind[e.Id] == LockKind.AfterAnotherCard) locked++; else free++;
                val += CardValue(e, db, g, enemies);
                ok = cost <= mana + coinCount && slots <= freeSlots;
            }
            if (!ok) continue;
            // A locked card needs another card first (The Coin counts as a card).
            if (locked > 0 && free == 0 && coinCount == 0) continue;
            // Using the coin only when it enables something more.
            if (cost > mana) val -= 0.8;
            if (val > bestVal + 0.01 || (Math.Abs(val - bestVal) < 0.01 && cost < bestCost)) { bestVal = val; bestMask = mask; bestCost = cost; }
        }
        if (bestMask != 0)
        {
            // Free cards first, then the ones that unlock.
            var chosen = playable.Where((e, i) => (bestMask & (1 << i)) != 0)
                                 .OrderBy(e => lockKind[e.Id] == LockKind.AfterAnotherCard ? 1 : 0).ThenBy(e => e.Cost).ToList();
            // Copies of the same card are shown once with a count ("2× Static Shock").
            var names = chosen.Select(e => N(e, db) + (lockKind[e.Id] == LockKind.AfterAnotherCard ? " (depois)" : "") + Target(e, db, enemies))
                              .GroupBy(x => x).Select(gr => gr.Count() > 1 ? $"{gr.Count()}× {gr.Key}" : gr.Key).ToList();
            bool usesLocked = chosen.Any(e => lockKind[e.Id] == LockKind.AfterAnotherCard);
            bool onlyLocked = chosen.All(e => lockKind[e.Id] == LockKind.AfterAnotherCard);
            var coinNote = bestCost > mana || (usesLocked && onlyLocked) ? " (use A Moeda primeiro)" : "";
            var lockNote = usesLocked ? " Jogue nessa ordem: a carta travada só libera depois de outra carta." : "";
            list.Add(new(SuggestionKind.Play, "Jogue: " + string.Join(" → ", names),
                $"Usa {bestCost} de {mana} de mana{coinNote}. " + Why(chosen, db, enemies) + lockNote));
        }

        // Tell the player which cards are stuck and why.
        foreach (var h in hand.Where(h => lockKind[h.Id] != LockKind.None))
        {
            if (bestMask != 0 && playable.Where((e, i) => (bestMask & (1 << i)) != 0).Contains(h)) continue;
            list.Add(new(SuggestionKind.Locked, $"{N(h, db)} está travada", "Ela " + CardLocks.Hint(g, h, db) + "."));
        }

        // ---- Hero power with leftover mana ----
        var hp = me.HeroPower;
        if (hp != null && !hp.Has("EXHAUSTED") && hp.Cost <= mana - Math.Min(mana, bestCost) && (options == null || options.ContainsKey(hp.Id)))
            list.Add(new(SuggestionKind.HeroPower, $"Use o Poder Heroico ({N(hp, db)})", $"Sobra {mana - Math.Min(mana, bestCost)} de mana depois das jogadas."));

        if (list.Count == 0)
            list.Add(new(SuggestionKind.Info, "Nada vantajoso agora", "Sem trocas boas nem cartas jogáveis: vale passar o turno."));
        return list;
    }

    static IEnumerable<Suggestion> Mulligan(GameState g, CardDatabase db)
    {
        var keep = new List<string>(); var toss = new List<string>();
        foreach (var e in g.Me.Hand)
        {
            if (e.CardId.Contains("COIN")) continue;
            var c = db.Get(e.CardId);
            if (c == null) continue;
            bool good = c.Cost <= 2 || (c.Cost == 3 && c.IsMinion) || (c.IsSpell && c.Cost <= 3 && CardEffects.Get(c).MinionOnly + CardEffects.Get(c).Any + CardEffects.Get(c).AoeMinions > 0);
            (good ? keep : toss).Add(c.Name);
        }
        if (keep.Count > 0) yield return new(SuggestionKind.Mulligan, "Mulligan: mantenha " + string.Join(", ", keep), "Cartas baratas garantem jogadas nos primeiros turnos.");
        if (toss.Count > 0) yield return new(SuggestionKind.Mulligan, "Troque: " + string.Join(", ", toss), "Custam caro para o começo; a não ser que sejam peças-chave do seu deck.");
    }

    static double CardValue(Entity e, CardDatabase db, GameState g, List<Entity> enemies)
    {
        var c = db.Get(e.CardId);
        double v = Math.Max(0, e.Cost) + 0.2; // spending mana is good by itself
        if (c == null) return v;
        var eff = CardEffects.Get(c);
        if (c.IsMinion)
        {
            v += (e.Attack + e.GetInt("HEALTH")) * 0.15;
            if (g.Me.Minions.Count < enemies.Count) v += 0.6;
            if (e.Has("TAUNT") || c.Has("TAUNT")) v += g.Opponent.Minions.Sum(m => m.Attack) > 0 ? 0.6 : 0.1;
        }
        int removal = Math.Max(eff.MinionOnly, eff.Any);
        if (removal > 0)
        {
            var kill = enemies.Where(m => m.Health <= removal && !m.Has("DIVINE_SHIELD")).OrderByDescending(m => m.Attack).FirstOrDefault();
            v += kill != null ? 0.8 + kill.Attack * 0.3 : -0.8;
        }
        if (eff.AoeMinions > 0)
        {
            int kills = enemies.Count(m => m.Health <= eff.AoeMinions);
            v += kills >= 2 ? kills * 0.9 : -1.2;
        }
        if (c.IsWeapon && g.Me.Weapon != null) v -= 1;
        if (c.IsSecret && g.Me.Secrets.Any(s => s.CardId == e.CardId)) v -= 5; // same secret can't be played twice
        return v;
    }

    static string Target(Entity e, CardDatabase db, List<Entity> enemies)
    {
        var c = db.Get(e.CardId);
        if (c == null) return "";
        var eff = CardEffects.Get(c);
        int dmg = Math.Max(eff.MinionOnly, eff.Any);
        if (dmg <= 0) return "";
        var kill = enemies.Where(m => m.Health <= dmg && !m.Has("DIVINE_SHIELD")).OrderByDescending(m => m.Attack).FirstOrDefault();
        return kill != null ? $" → {N(kill, db)}" : eff.Any > 0 ? " → rosto" : "";
    }

    static string Why(List<Entity> chosen, CardDatabase db, List<Entity> enemies)
    {
        var parts = new List<string>();
        if (chosen.Any(e => db.Get(e.CardId)?.IsMinion == true)) parts.Add("ocupa o campo");
        if (chosen.Any(e => { var c = db.Get(e.CardId); var f = CardEffects.Get(c); return Math.Max(f.MinionOnly, f.Any) > 0 || f.AoeMinions > 0; }) && enemies.Count > 0)
            parts.Add("remove ameaças");
        return parts.Count > 0 ? "Bom porque " + string.Join(" e ", parts) + "." : "Melhor uso da mana neste turno.";
    }

    static double Text(Entity e, CardDatabase db)
    {
        double v = 0;
        if (e.Has("TAUNT")) v += 0.5;
        if (e.Has("DIVINE_SHIELD")) v += 1;
        if (e.Has("WINDFURY")) v += e.Attack * 0.5;
        if (e["SPELLPOWER"] > 0) v += 1;
        if (e.Has("LIFESTEAL")) v += 0.5;
        if (e.Has("POISONOUS")) v += 1.5;
        var c = db.Get(e.KnownCardId);
        if (c != null && (c.Has("AURA") || c.Has("TRIGGER_VISUAL"))) v += 1;
        if (c?.Rarity == "LEGENDARY") v += 1;
        return v;
    }

    static string N(Entity e, CardDatabase db) => db.Get(e.KnownCardId)?.Name ?? "carta";
}

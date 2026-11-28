using Arcano.Core.Analysis;
using Arcano.Core.Game;

namespace Arcano.Tests;

/// <summary>Hand-built boards with known answers.</summary>
public class DamageTests
{
    sealed class Board
    {
        public readonly GameState G = new() { LocalPlayerId = 1 };
        int _next = 10;
        public Board(int myMana = 10, int oppHp = 30, int oppArmor = 0, bool myTurn = true)
        {
            G.Entities[1] = new Entity(1);
            G.GameEntity.Tags["TURN"] = "9"; G.GameEntity.Tags["STEP"] = "MAIN_ACTION"; G.GameEntity.Tags["STATE"] = "RUNNING";
            G.PlayerEntityByPlayerId[1] = 2; G.PlayerEntityByPlayerId[2] = 3;
            var p1 = Add(2, "", 1); p1.Tags["RESOURCES"] = myMana.ToString(); p1.Tags["CURRENT_PLAYER"] = myTurn ? "1" : "0";
            p1.Tags["HERO_ENTITY"] = "4";
            var p2 = Add(3, "", 2); p2.Tags["HERO_ENTITY"] = "5"; p2.Tags["CURRENT_PLAYER"] = myTurn ? "0" : "1"; p2.Tags["RESOURCES"] = "9";
            var h1 = Add(4, "HERO_08", 1, "PLAY", "HERO"); h1.Tags["HEALTH"] = "30";
            var h2 = Add(5, "HERO_01", 2, "PLAY", "HERO"); h2.Tags["HEALTH"] = "30"; h2.Tags["DAMAGE"] = (30 - oppHp).ToString(); h2.Tags["ARMOR"] = oppArmor.ToString();
        }
        public Entity Add(int id, string card, int ctrl, string zone = "", string type = "")
        {
            var e = new Entity(id) { CardId = card };
            e.Tags["CONTROLLER"] = ctrl.ToString();
            if (zone != "") e.Tags["ZONE"] = zone;
            if (type != "") e.Tags["CARDTYPE"] = type;
            G.Entities[id] = e;
            return e;
        }
        public Entity Minion(int ctrl, int atk, int hp, params string[] tags)
        {
            var e = Add(_next++, "CS2_182", ctrl, "PLAY", "MINION");
            e.Tags["ATK"] = atk.ToString(); e.Tags["HEALTH"] = hp.ToString(); e.Tags["ZONE_POSITION"] = _next.ToString();
            foreach (var t in tags) e.Tags[t] = "1";
            return e;
        }
        public Entity Hand(string card, int cost, int atk = 0)
        {
            var e = Add(_next++, card, 1, "HAND", TestData.Cards.Get(card)!.Type);
            e.Tags["COST"] = cost.ToString(); if (atk > 0) e.Tags["ATK"] = atk.ToString();
            return e;
        }
    }

    [Fact]
    public void BoardPlusFireball_IsLethal()
    {
        var b = new Board(myMana: 4, oppHp: 12);
        b.Minion(1, 3, 3); b.Minion(1, 4, 2);
        b.Hand("CS2_029", 4); // Fireball 6
        var r = DamageCalculator.Compute(b.G, TestData.Cards);
        Assert.Equal(13, r.Guaranteed);
        Assert.True(r.IsLethal);
    }

    [Fact]
    public void NotEnoughMana_ForFireball()
    {
        var b = new Board(myMana: 3, oppHp: 12);
        b.Minion(1, 3, 3); b.Minion(1, 4, 2);
        b.Hand("CS2_029", 4);
        var r = DamageCalculator.Compute(b.G, TestData.Cards);
        Assert.Equal(7, r.Guaranteed);
        Assert.False(r.IsLethal);
    }

    [Fact]
    public void SummoningSickMinion_DoesNotCount()
    {
        var b = new Board(oppHp: 30);
        b.Minion(1, 5, 5, "EXHAUSTED");
        b.Minion(1, 2, 2);
        Assert.Equal(2, DamageCalculator.Compute(b.G, TestData.Cards).Guaranteed);
    }

    [Fact]
    public void Taunt_IsClearedWithSmallestAttacker()
    {
        var b = new Board(oppHp: 30);
        b.Minion(1, 2, 2); b.Minion(1, 5, 5); b.Minion(1, 6, 6);
        b.Minion(2, 1, 2, "TAUNT");
        // 2-attack minion kills the 1/2 taunt, 5+6 go face.
        Assert.Equal(11, DamageCalculator.Compute(b.G, TestData.Cards).Guaranteed);
    }

    [Fact]
    public void DivineShieldTaunt_NeedsTwoHits()
    {
        var b = new Board(oppHp: 30);
        b.Minion(1, 1, 1); b.Minion(1, 3, 3); b.Minion(1, 4, 4);
        b.Minion(2, 1, 3, "TAUNT", "DIVINE_SHIELD");
        // 1 pops the shield, 3 kills it, 4 face.
        Assert.Equal(4, DamageCalculator.Compute(b.G, TestData.Cards).Guaranteed);
    }

    [Fact]
    public void Windfury_AttacksTwice_AndArmorCounts()
    {
        var b = new Board(oppHp: 10, oppArmor: 2);
        b.Minion(1, 3, 3, "WINDFURY");
        b.Minion(1, 6, 3);
        var r = DamageCalculator.Compute(b.G, TestData.Cards);
        Assert.Equal(12, r.Guaranteed);
        Assert.Equal(12, r.OpponentHealth);
        Assert.True(r.IsLethal);
    }

    [Fact]
    public void SpellDamage_BoostsSpells()
    {
        var b = new Board(myMana: 4, oppHp: 30);
        b.Minion(1, 0, 3, "SPELLPOWER").Tags["SPELLPOWER"] = "2";
        b.Hand("CS2_029", 4);
        Assert.Equal(8, DamageCalculator.Compute(b.G, TestData.Cards).Guaranteed);
    }

    [Fact]
    public void Knapsack_PicksBestCardsForMana()
    {
        var b = new Board(myMana: 5, oppHp: 30);
        b.Hand("CS2_029", 4);    // Fireball 6 for 4
        b.Hand("EX1_277", 1);    // Arcane Missiles 3 random for 1 — empty enemy board: all face
        b.Hand("CS2_024", 2);    // Frostbolt 3 for 2
        var r = DamageCalculator.Compute(b.G, TestData.Cards);
        Assert.Equal(9, r.Guaranteed); // Fireball + Missiles (5 mana) beats Frostbolt + Missiles (3 → 6)
    }

    [Fact]
    public void BoardAndHand_AreSplit()
    {
        var b = new Board(myMana: 4, oppHp: 30);
        b.Minion(1, 3, 3); b.Minion(1, 4, 2);
        b.Hand("CS2_029", 4);   // Fireball 6
        b.Hand("TIME_218", 0);  // Static Shock: +1 hero attack comes from the hand
        var r = DamageCalculator.Compute(b.G, TestData.Cards);
        Assert.Equal(14, r.Guaranteed);
        Assert.Equal(7, r.BoardDamage);
        Assert.Equal(7, r.HandDamage);
    }

    [Fact]
    public void LockedCard_IsNotCounted()
    {
        var b = new Board(myMana: 10, oppHp: 30);
        b.Hand("CS2_029", 4).Tags["LITERALLY_UNPLAYABLE"] = "1";   // locked by an effect we can't resolve
        Assert.Equal(0, DamageCalculator.Compute(b.G, TestData.Cards).Guaranteed);
    }

    [Fact]
    public void LockedUntilAnotherCard_NeedsAnotherCardFirst()
    {
        // Charge minion locked by Low Security Wing: playable only after another card.
        var b = new Board(myMana: 4, oppHp: 30);
        var wing = b.Add(90, "JAIL_987", 1, "GRAVEYARD", "SPELL");
        var locked = b.Hand("CS2_029", 4);
        locked.Tags["LITERALLY_UNPLAYABLE"] = "1"; locked.Tags["DISPLAYED_CREATOR"] = wing.Id.ToString();
        // No other card in hand: can't unlock.
        Assert.Equal(0, DamageCalculator.Compute(b.G, TestData.Cards).Guaranteed);

        // A 0-cost card to play first: now Fireball counts, and the plan says to play it first.
        b.Hand("CS2_182", 0);
        var r = DamageCalculator.Compute(b.G, TestData.Cards);
        Assert.Equal(6, r.Guaranteed);
        Assert.Contains(r.Steps, s => s.Contains("destravar"));
    }

    [Fact]
    public void ExtraAttacksThisTurn_Count()
    {
        var b = new Board(oppHp: 30);
        b.Minion(1, 4, 4).Tags["EXTRA_ATTACKS_THIS_TURN"] = "1";
        Assert.Equal(8, DamageCalculator.Compute(b.G, TestData.Cards).Guaranteed);
    }

    [Fact]
    public void RebornTaunt_NeedsASecondKill()
    {
        var b = new Board(oppHp: 30);
        b.Minion(1, 2, 2); b.Minion(1, 1, 1); b.Minion(1, 5, 5);
        b.Minion(2, 1, 2, "TAUNT", "REBORN");
        // 2 kills it, 1 kills the reborn copy, 5 goes face.
        Assert.Equal(5, DamageCalculator.Compute(b.G, TestData.Cards).Guaranteed);
    }

    [Fact]
    public void ElusiveTaunt_CantBeRemovedWithSpells()
    {
        var b = new Board(myMana: 4, oppHp: 30);
        b.Minion(1, 5, 5);
        b.Minion(2, 1, 6, "TAUNT", "ELUSIVE");
        b.Hand("CS2_029", 4); // Fireball can't target it: goes face instead, the 5/5 stays blocked
        var r = DamageCalculator.Compute(b.G, TestData.Cards);
        Assert.Equal(6, r.Guaranteed);
        Assert.True(r.TauntsBlock);
    }

    [Fact]
    public void RushMinionFromHand_ClearsTaunt()
    {
        var b = new Board(myMana: 3, oppHp: 30);
        b.Minion(1, 6, 6);
        b.Minion(2, 1, 3, "TAUNT");
        var rush = b.Hand("CS2_182", 3, atk: 3);
        rush.Tags["RUSH"] = "1"; rush.Tags["CARDTYPE"] = "MINION";
        Assert.Equal(6, DamageCalculator.Compute(b.G, TestData.Cards).Guaranteed);
    }

    [Fact]
    public void Advisor_ExplainsLockedCards()
    {
        var b = new Board(myMana: 5, oppHp: 30);
        var locked = b.Hand("CS2_182", 4, atk: 4);
        locked.Tags["LITERALLY_UNPLAYABLE"] = "1"; locked.Tags["CARDTYPE"] = "MINION";
        var s = PlayAdvisor.Advise(b.G, TestData.Cards, DamageCalculator.Compute(b.G, TestData.Cards));
        Assert.DoesNotContain(s, x => x.Kind == SuggestionKind.Play);
        Assert.Contains(s, x => x.Title.Contains("travada"));
    }

    [Fact]
    public void ImmuneHero_IsNeverLethal()
    {
        var b = new Board(oppHp: 1);
        b.Minion(1, 5, 5);
        b.G.Get(5)!.Tags["IMMUNE"] = "1";
        Assert.False(DamageCalculator.Compute(b.G, TestData.Cards).IsLethal);
    }

    [Fact]
    public void OpponentThreat_CountsTheirBoard()
    {
        var b = new Board();
        b.Minion(2, 4, 4); b.Minion(2, 3, 1, "WINDFURY");
        var r = DamageCalculator.Compute(b.G, TestData.Cards);
        Assert.Equal(10, r.OpponentThreat);
    }

    [Fact]
    public void Advisor_SuggestsLethalFirst()
    {
        var b = new Board(myMana: 4, oppHp: 10);
        b.Minion(1, 5, 5);
        b.Hand("CS2_029", 4);
        var s = PlayAdvisor.Advise(b.G, TestData.Cards, DamageCalculator.Compute(b.G, TestData.Cards));
        Assert.Equal(SuggestionKind.Lethal, s[0].Kind);
    }

    [Fact]
    public void Advisor_FindsGoodTrade()
    {
        var b = new Board(myMana: 0, oppHp: 30);
        b.Minion(1, 4, 5);
        b.Minion(2, 3, 3);
        var s = PlayAdvisor.Advise(b.G, TestData.Cards, DamageCalculator.Compute(b.G, TestData.Cards));
        Assert.Contains(s, x => x.Kind == SuggestionKind.Trade);
    }
}

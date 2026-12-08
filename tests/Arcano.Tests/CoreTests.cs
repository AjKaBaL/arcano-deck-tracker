using Arcano.Core;
using Arcano.Core.Analysis;
using Arcano.Core.Cards;
using Arcano.Core.Decks;
using Arcano.Core.Game;
using Arcano.Core.Tracking;
using Xunit.Abstractions;

namespace Arcano.Tests;

public class CoreTests(ITestOutputHelper output)
{
    [Fact]
    public void DeckCode_RoundTrips()
    {
        const string code = "AAECAaoIBNGbB9DbB9/lB52CCA3QnQfwqgf8rQe8sQfDwAfTwAf3wAfH2wfK2wfN2wfa3wfg9ge3/gcAAA==";
        var d = DeckCode.Decode("### Mug Shaman\n# Deck ID: 1\n" + code + "\n");
        Assert.Equal(DeckFormat.Standard, d.Format);
        Assert.Equal(30, d.Cards.Sum(c => c.Count));
        var again = DeckCode.Decode(DeckCode.Encode(d.Format, d.Heroes[0], d.Cards.ToDictionary(c => c.DbfId, c => c.Count)));
        Assert.Equal(d.Cards.OrderBy(c => c.DbfId), again.Cards.OrderBy(c => c.DbfId));
    }

    [Fact]
    public void Deck_ResolvesAllCards()
    {
        var deck = Deck.FromCode("AAECAaoIBNGbB9DbB9/lB52CCA3QnQfwqgf8rQe8sQfDwAfTwAf3wAfH2wfK2wfN2wfa3wfg9ge3/gcAAA==", "Mug", TestData.Cards);
        Assert.Equal("SHAMAN", deck.HeroClass);
        Assert.Equal(30, deck.Resolve(TestData.Cards).Sum(x => x.Count));
    }

    [Fact]
    public void DecksLog_FindsDecksAndQueuedDeck()
    {
        foreach (var f in TestData.DecksLogs())
        {
            var p = new DecksLogParser();
            var seen = new List<DecksLogParser.DeckEntry>();
            p.DeckSeen += seen.Add;
            foreach (var l in File.ReadLines(f)) p.Feed(l);
            Assert.NotEmpty(seen);
            Assert.All(seen, e => Assert.StartsWith("AAE", e.Code));
        }
    }

    [Theory]
    [InlineData("CS2_029", 0, 6, 0, 0)]     // Fireball: any target
    [InlineData("HERO_05bp", 2, 0, 0, 0)]    // Steady Shot: enemy hero
    [InlineData("TIME_218", 0, 0, 1, 1)]    // Static Shock: minion only, +1 hero attack
    [InlineData("CS2_093", 2, 0, 0, 0)]     // Consecration: all enemies
    public void CardEffects_ReadsDamage(string id, int face, int any, int minion, int heroAtk)
    {
        var c = TestData.Cards.Get(id);
        Assert.NotNull(c);
        var e = CardEffects.Parse(c!);
        Assert.Equal(face, e.Face);
        Assert.Equal(any, e.Any);
        Assert.Equal(minion, e.MinionOnly);
        Assert.Equal(heroAtk, e.HeroAttack);
    }

    [Fact]
    public void CardEffects_ArcaneMissilesIsRandom()
    {
        var e = CardEffects.Parse(TestData.Cards.Get("EX1_277")!);
        Assert.Equal(3, e.RandomSplit);
        Assert.True(e.SpellDamageApplies);
    }

    [Fact]
    public void RealLogs_ParseEveryGame()
    {
        var logs = TestData.PowerLogs().ToList();
        if (logs.Count == 0) { output.WriteLine("Sem logs locais em Fixtures; teste ignorado."); return; }
        int games = 0, ended = 0;
        foreach (var f in logs)
        {
            var p = new PowerLogParser();
            var ends = new List<GameState>();
            p.GameEnded += g => ends.Add(g);
            p.GameStarted += _ => games++;
            int analysed = 0;
            int lastTurn = -1;
            foreach (var line in File.ReadLines(f))
            {
                p.Feed(line);
                var g = p.Game;
                if (g != null && g.LocalPlayerId != 0 && g.Turn != lastTurn && !g.IsOver)
                {
                    lastTurn = g.Turn;
                    var d = DamageCalculator.Compute(g, TestData.Cards);
                    PlayAdvisor.Advise(g, TestData.Cards, d);
                    DeckTracking.MyDeck(g, null, TestData.Cards);
                    DeckTracking.OpponentHand(g, TestData.Cards);
                    analysed++;
                    Assert.True(d.OpponentHealth is >= 0 and <= 200);
                    Assert.True(d.Guaranteed >= 0);
                }
            }
            foreach (var g in ends)
            {
                ended++;
                if (g.LocalPlayerId == 0) output.WriteLine($"SEM JOGADOR LOCAL: {Path.GetFileName(f)} {g.GameType} names={string.Join(",", g.PlayerNames.Values)} turn={g.Turn}");
                Assert.NotEqual(0, g.LocalPlayerId);
                var state = g.Me.PlayerEntity!.GetStr("PLAYSTATE");
                Assert.Contains(state, new[] { "WON", "LOST", "TIED", "CONCEDED" });
                output.WriteLine($"{Path.GetFileName(f)}: {g.GameType} {g.Me.HeroClass(TestData.Cards)} vs {g.Opponent.HeroClass(TestData.Cards)} → {state}, {g.PlayerTurn} turnos");
            }
            Assert.True(analysed > 0);
        }
        Assert.True(ended > 0);
        output.WriteLine($"{games} partidas iniciadas, {ended} terminadas");
    }

    [Fact]
    public void Tracker_ReplaysLogWithoutRecordingOldGames()
    {
        var log = TestData.PowerLogs().FirstOrDefault();
        if (log == null) return;
        var dir = Path.Combine(Path.GetTempPath(), "arcano-test-" + Guid.NewGuid().ToString("N"));
        var install = Path.Combine(dir, "HS");
        var session = Path.Combine(install, "Logs", "Hearthstone_2026_01_01_00_00_00");
        Directory.CreateDirectory(session);
        File.WriteAllText(Path.Combine(install, "Hearthstone.exe"), "");
        File.Copy(log, Path.Combine(session, "Power.log"));
        File.SetCreationTimeUtc(Path.Combine(session, "Power.log"), DateTime.UtcNow.AddHours(-1));
        Directory.CreateDirectory(Path.Combine(dir, "data", "cards"));
        foreach (var f in Directory.GetFiles(Path.Combine(TestData.FixturesDir, "cards")))
            File.Copy(f, Path.Combine(dir, "data", "cards", Path.GetFileName(f)));
        try
        {
            using var t = new Tracker(Path.Combine(dir, "data"));
            t.Settings.HearthstoneDir = install;
            t.Logs.PollOnce();
            Assert.Empty(t.Stats.Games);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}

public class CardDiffTests
{
    static CardInfo C(string id, int cost, int? atk, int? hp, string text) =>
        new() { Id = id, Name = id, Cost = cost, Attack = atk, Health = hp, TextEn = text, Text = text, Collectible = true, Type = "MINION" };

    [Fact]
    public void Diff_FindsNewBuffedNerfedAndChanged()
    {
        var old = new[] { C("A", 3, 3, 3, "x"), C("B", 2, 2, 2, "y"), C("C", 1, 1, 1, "z"), C("D", 5, 5, 5, "w") }.ToDictionary(c => c.Id);
        var fresh = new[] { C("A", 2, 3, 3, "x"), C("B", 3, 2, 2, "y"), C("C", 1, 1, 1, "z2"), C("E", 4, 4, 4, "new") };
        var d = CardDatabase.Diff(old, fresh).ToDictionary(c => c.CardId, c => c.Kind);
        Assert.Equal(CardChangeKind.Buffed, d["A"]);
        Assert.Equal(CardChangeKind.Nerfed, d["B"]);
        Assert.Equal(CardChangeKind.Changed, d["C"]);
        Assert.Equal(CardChangeKind.Removed, d["D"]);
        Assert.Equal(CardChangeKind.Added, d["E"]);
    }
}

public class OpponentDeckTests(ITestOutputHelper output)
{
    [Fact]
    public void OpponentDeck_FromRealGame_MakesValidCode()
    {
        if (!TestData.PowerLogs().Any()) return;
        GameState? ended = null;
        foreach (var log in TestData.PowerLogs().Reverse())
        {
            var p = new PowerLogParser();
            p.GameEnded += g => { if (g.IsSupported) ended ??= g; };
            foreach (var l in File.ReadLines(log)) { p.Feed(l); if (ended != null) break; }
            if (ended != null) break;
        }
        Assert.NotNull(ended);
        var db = TestData.Cards;
        var seen = OpponentDecks.Seen(ended!, db);
        Assert.NotEmpty(seen);
        var record = new GameRecord { OpponentClass = ended!.Opponent.HeroClass(db), Format = ended.FormatType, End = DateTimeOffset.Now, OpponentDeck = seen };
        var export = OpponentDecks.Build(record, db);
        Assert.NotNull(export);
        output.WriteLine(export!.Text);
        var decoded = DeckCode.Decode(export.Code);
        Assert.Equal(export.Known, decoded.Cards.Sum(c => c.Count));
        Assert.Equal(record.OpponentClass, db.GetByDbf(decoded.Heroes[0])!.CardClass);
        Assert.All(decoded.Cards, c => Assert.True(db.GetByDbf(c.DbfId)!.Collectible));
    }
}

public class SecretTests
{
    [Theory]
    [InlineData("EX1_610", SecretTrigger.HeroAttacked)]        // Explosive Trap
    [InlineData("EX1_287", SecretTrigger.SpellCast)]           // Counterspell
    [InlineData("EX1_609", SecretTrigger.MinionPlayed)]        // Snipe
    [InlineData("EX1_130", SecretTrigger.AnyAttack)]           // Noble Sacrifice
    [InlineData("EX1_136", SecretTrigger.FriendlyMinionDies)]  // Redemption
    [InlineData("EX1_611", SecretTrigger.EnemyMinionAttacks)]  // Freezing Trap
    [InlineData("EX1_594", SecretTrigger.MinionAttacksHero)]   // Vaporize
    [InlineData("EX1_295", SecretTrigger.None)]                // Ice Block (fatal damage: never ruled out)
    public void Classifies_Triggers(string id, SecretTrigger expected)
    {
        var c = TestData.Cards.Get(id);
        Assert.NotNull(c);
        Assert.Equal(expected, SecretTriggers.Of(c!));
    }

    [Fact]
    public void PlayingAMinion_RulesOutMinionSecrets_WhenNothingFires()
    {
        var g = new GameState { LocalPlayerId = 1 };
        g.Entities[1] = new Entity(1); g.GameEntity.Tags["TURN"] = "5"; g.GameEntity.Tags["STEP"] = "MAIN_ACTION";
        g.PlayerEntityByPlayerId[1] = 2; g.PlayerEntityByPlayerId[2] = 3;
        Entity Add(int id, string card, int ctrl, string zone, string type)
        {
            var e = new Entity(id) { CardId = card };
            e.Tags["CONTROLLER"] = ctrl.ToString(); e.Tags["ZONE"] = zone; e.Tags["CARDTYPE"] = type;
            g.Entities[id] = e; return e;
        }
        Add(2, "", 1, "PLAY", "PLAYER").Tags["CURRENT_PLAYER"] = "1";
        Add(3, "", 2, "PLAY", "PLAYER").Tags["HERO_ENTITY"] = "5";
        Add(5, "HERO_05", 2, "PLAY", "HERO");
        var secret = Add(20, "", 2, "SECRET", "SPELL");
        secret.Tags["SECRET"] = "1"; secret.Tags["CLASS"] = "HUNTER";
        var minion = Add(30, "CS2_182", 1, "HAND", "MINION");

        var db = TestData.Cards;
        var before = SecretTracker.Candidates(g, secret, db, SecretTrigger.None);
        Assert.Contains(before, c => c.Id.EndsWith("EX1_609")); // Snipe possible

        g.SecretInfo.BlockStarted(g, "PLAY", minion, null);
        minion.Tags["ZONE"] = "PLAY";
        g.SecretInfo.BlockEnded(g);   // secret still hidden → not Snipe-like

        var after = SecretTracker.Candidates(g, secret, db, g.SecretInfo.RuledOut[secret.Id]);
        Assert.DoesNotContain(after, c => SecretTriggers.Of(c) == SecretTrigger.MinionPlayed);
        Assert.Contains(after, c => c.Id.EndsWith("EX1_610")); // Explosive Trap still possible
        Assert.True(after.Count < before.Count);
    }
}

public class PredictionTests(ITestOutputHelper output)
{
    [Fact]
    public void RecognisesAnOpponentDeckSeenBefore()
    {
        var db = TestData.Cards;
        foreach (var log in TestData.PowerLogs().Reverse())
        {
            // 1) Full game → what the opponent showed becomes "history".
            var lines = File.ReadAllLines(log);
            var p = new PowerLogParser();
            GameState? ended = null; int endLine = -1;
            p.GameEnded += g => { if (ended == null && g.IsSupported) ended = g; };
            for (int i = 0; i < lines.Length && ended == null; i++) { p.Feed(lines[i]); endLine = i; }
            if (ended == null) continue;
            var full = OpponentDecks.Seen(ended, db);
            if (full.Values.Sum() < 10) continue;
            var history = new[] { new GameRecord { OpponentClass = ended.Opponent.HeroClass(db), OpponentDeck = full, End = DateTimeOffset.Now.AddDays(-1) } };

            // 2) Same game again, stopped once the opponent has shown a few cards.
            var p2 = new PowerLogParser();
            DeckPrediction? pred = null;
            for (int i = 0; i <= endLine; i++)
            {
                p2.Feed(lines[i]);
                var g = p2.Game;
                if (g == null || g.LocalPlayerId == 0 || i % 50 != 0) continue;
                var seenNow = OpponentDecks.Seen(g, db).Values.Sum();
                if (seenNow >= 4) { pred = DeckPredictor.Predict(g, db, history); break; }
            }
            Assert.NotNull(pred);
            output.WriteLine($"{pred!.Common}/{pred.SeenNow} iguais; podem vir: " + string.Join(", ", pred.Upcoming.Select(u => $"{u.Count}x {u.Card.Name}")));
            Assert.NotEmpty(pred.Upcoming);
            return;
        }
    }

    [Fact]
    public void NoPrediction_ForUnrelatedDecks()
    {
        var db = TestData.Cards;
        var g = new GameState { LocalPlayerId = 1 };
        Assert.Null(DeckPredictor.Predict(g, db, []));
    }
}

public class DeckDrawTests
{
    [Fact]
    public void ChanceRisesAsCardsAreDrawn_AndAddedCardsShow()
    {
        var db = TestData.Cards;
        var deck = Deck.FromCode("AAECAaoIBNGbB9DbB9/lB52CCA3QnQfwqgf8rQe8sQfDwAfTwAf3wAfH2wfK2wfN2wfa3wfg9ge3/gcAAA==", "Mug", db);
        var g = new GameState { LocalPlayerId = 1 };
        g.Entities[1] = new Entity(1); g.GameEntity.Tags["TURN"] = "3";
        g.PlayerEntityByPlayerId[1] = 2;
        int id = 10;
        var list = deck.Resolve(db).SelectMany(x => Enumerable.Repeat(x.Card, x.Count)).ToList();
        var entities = new List<Entity>();
        foreach (var c in list)
        {
            var e = new Entity(id++);
            e.Tags["CONTROLLER"] = "1"; e.SetTag("ZONE", "DECK", 1);
            g.Entities[e.Id] = e; entities.Add(e);
        }
        var single = list.First(c => list.Count(x => x.Id == c.Id) == 1);

        double Chance() => DeckTracking.MyDeck(g, deck, db).Cards.First(t => t.Card.Id == single.Id).DrawChance;
        double before = Chance();                       // 1/30
        // Draw three other cards.
        foreach (var e in entities.Where((e, i) => list[i].Id != single.Id).Take(3))
        {
            e.CardId = list[entities.IndexOf(e)].Id; e.SetTag("ZONE", "HAND", 3);
        }
        double after = Chance();                        // 1/27
        Assert.Equal(1.0 / 30, before, 3);
        Assert.Equal(1.0 / 27, after, 3);

        // One known card and one hidden card shuffled into the deck.
        var known = new Entity(id++) { CardId = single.Id };
        known.Tags["CONTROLLER"] = "1"; known.Tags["CREATOR"] = "5"; known.SetTag("ZONE", "DECK", 3);
        var hidden = new Entity(id++);
        hidden.Tags["CONTROLLER"] = "1"; hidden.Tags["CREATOR"] = "5"; hidden.SetTag("ZONE", "DECK", 3);
        g.Entities[known.Id] = known; g.Entities[hidden.Id] = hidden;

        var (cards, size) = DeckTracking.MyDeck(g, deck, db);
        Assert.Equal(29, size);
        Assert.Contains(cards, t => t.Created && t.Card.Id == single.Id);
        Assert.Equal(1, DeckTracking.UnknownAddedToDeck(g));
    }
}

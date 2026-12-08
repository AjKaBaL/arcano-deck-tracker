using System.Windows.Media;
using Arcano.Core;
using Arcano.Core.Analysis;
using Arcano.Core.Settings;

namespace Arcano.App.Overlay;

/// <summary>One line of the opponent's hand list: a coloured chip (turn drawn, coin, known card…) and a description.</summary>
public sealed record HandRow(string Slot, string Chip, string Label, string Detail, Brush Accent, Brush Fill);
/// <summary>Badge drawn under one card of the opponent's hand.</summary>
public sealed record HandMarker(string Top, string Bottom, Brush Accent, Brush Fill);
public sealed record SuggestionRow(string Icon, string Title, string Detail, Brush Accent, Brush Soft);

/// <summary>What the overlay shows, built once per snapshot.</summary>
public sealed class OverlayViewModel
{
    public bool Visible { get; init; }
    public bool ShowMyDeck { get; init; }
    public bool ShowOpponent { get; init; }
    public bool ShowAssistant { get; init; }
    public bool ShowDamage { get; init; }
    public bool ShowThreat { get; init; }

    public string DeckTitle { get; init; } = "";
    public string DeckSubtitle { get; init; } = "";
    public string DeckAddedNote { get; init; } = "";
    public string DeckClass { get; init; } = "";
    public string DeckCount { get; init; } = "";
    public string HandCount { get; init; } = "";
    public string OppHandCount { get; init; } = "";
    public string OppDeckCount { get; init; } = "";
    public List<CardRow> MyCards { get; init; } = [];

    public string OppClass { get; init; } = "";
    public string OppTitle { get; init; } = "";
    public string OppSubtitle { get; init; } = "";
    public List<HandRow> OppHand { get; init; } = [];
    public List<HandMarker> OppMarkers { get; init; } = [];
    public bool ShowMarkers { get; init; }
    public List<CardRow> OppPlayed { get; init; } = [];
    public string Secrets { get; init; } = "";
    public string PredTitle { get; init; } = "";
    public List<CardRow> PredCards { get; init; } = [];

    public string DamageCaption { get; init; } = "";
    public string DamageText { get; init; } = "";
    public string DamageDetail { get; init; } = "";
    public string BoardDamageText { get; init; } = "";
    public string HandDamageText { get; init; } = "";
    public string HealthText { get; init; } = "";
    public string MissingText { get; init; } = "";
    public double DamageRatio { get; init; }
    public bool Lethal { get; init; }
    public bool MaybeLethal { get; init; }
    public string ThreatText { get; init; } = "";
    public bool InDanger { get; init; }
    public List<SuggestionRow> Suggestions { get; init; } = [];
    public string TurnText { get; init; } = "";

    /// <summary>Example content so the panels can be placed when no match is running.</summary>
    public static OverlayViewModel Sample(Arcano.Core.Cards.CardDatabase db, AppSettings set)
    {
        var res = System.Windows.Application.Current.Resources;
        Brush B(string k) => (Brush)res[k];
        var cards = db.All.Where(c => c.Collectible && c.IsMinion && c.Set == "CORE").GroupBy(c => c.Cost).OrderBy(g => g.Key)
                      .Select(g => g.First()).Take(10).ToList();
        return new OverlayViewModel
        {
            Visible = true, ShowMyDeck = set.ShowMyDeck, ShowOpponent = set.ShowOpponentPanel, ShowAssistant = true,
            ShowDamage = set.DamagePrediction, ShowThreat = set.ShowOpponentThreat, ShowMarkers = set.OpponentHandMarkers,
            DeckTitle = "Seu deck (exemplo)", DeckCount = "20", HandCount = "5", DeckClass = "MAGE",
            MyCards = cards.Select(c => CardRow.From(c, 2, 2, 0.1, true, set.ShowDrawChance)).ToList(),
            OppClass = "PALADIN", OppTitle = "Oponente (exemplo)", OppHandCount = "6", OppDeckCount = "18",
            OppPlayed = cards.Take(4).Select(c => CardRow.From(c, 1, 1, dimWhenEmpty: false)).ToList(),
            OppMarkers = [new("T1", "", B("Text"), B("Surface2")), new("T1", "", B("Text"), B("Surface2")), new("T2", "", B("Text"), B("Surface2")),
                          new("Moeda", "", B("Accent"), B("Surface")), new("T3", "", B("Text"), B("Surface2")), new("T4", "", B("Text"), B("Surface2"))],
            DamageCaption = "Dano total neste turno", DamageText = "12", HealthText = "24", MissingText = "faltam 12", DamageRatio = 0.5,
            BoardDamageText = "8", HandDamageText = "4", ThreatText = "Oponente ameaça 7 de dano no próximo turno · sua vida 22",
            Suggestions = [new("Play24", "Jogue: exemplo de dica", "As dicas aparecem aqui durante a partida", B("Secondary"), B("Line"))],
            TurnText = "Exemplo",
        };
    }

    static string Short(string name) => name.Length <= 11 ? name : name[..10].TrimEnd() + "…";

    public static OverlayViewModel Build(MatchSnapshot s, AppSettings set)
    {
        if (!s.InGame || !set.OverlayEnabled) return new OverlayViewModel();
        var res = System.Windows.Application.Current.Resources;
        Brush B(string k) => (Brush)res[k];

        var cards = s.MyDeck.Where(c => !set.HideDrawnCards || c.Remaining > 0 || c.Total == 0)
            .Select(c => CardRow.From(c.Card, c.Total == 0 ? 1 : c.Remaining, c.Total, c.DrawChance, c.Total > 0, set.ShowDrawChance) with { Added = c.Created })
            .ToList();
        var hasDeck = s.DeckName.Length > 0;

        var hand = s.OpponentHand.Select(h =>
        {
            string turn = h.TurnDrawn is int t && t > 0 ? $"T{t}" : "T1";
            string slot = h.Slot.ToString();
            if (h.IsCoin) return new HandRow(slot, "Moeda", "A Moeda", "", B("Accent"), B("Surface2"));
            if (h.Known != null) return new HandRow(slot, turn, h.Known.Name, "carta conhecida", B("Good"), B("GoodSoft"));
            if (h.CreatedBy != null) return new HandRow(slot, "Criada", "Carta criada", $"por {h.CreatedBy.Name}", B("Secondary"), B("Surface2"));
            if (h.Mulliganed) return new HandRow(slot, turn, "Comprada de novo", "trocada no mulligan", B("Warn"), B("WarnSoft"));
            return new HandRow(slot, turn, h.TurnDrawn is > 1 ? $"Comprada no turno {h.TurnDrawn}" : "Mão inicial", "", B("Muted"), B("Surface2"));
        }).ToList();

        var markers = s.OpponentHand.Select(h =>
        {
            string turn = h.TurnDrawn is int t && t > 0 ? $"T{t}" : "T1";
            if (h.IsCoin) return new HandMarker("Moeda", "", B("Accent"), B("Surface"));
            if (h.Known != null) return new HandMarker(turn, Short(h.Known.Name), B("Good"), B("GoodSoft"));
            if (h.CreatedBy != null) return new HandMarker(turn, "criada", B("Secondary"), B("Surface"));
            if (h.Mulliganed) return new HandMarker(turn, "trocada", B("Secondary"), B("Surface"));
            return new HandMarker(turn, "", B("Text"), B("Surface2"));
        }).ToList();
        if (set.HandMarkerReverse) markers.Reverse();

        var played = s.OpponentPlayed.GroupBy(p => p.Card.Id)
            .Select(g => CardRow.From(g.First().Card, g.Count(), g.Count(), dimWhenEmpty: false))
            .OrderBy(r => r.Cost).ToList();

        var d = s.Damage;
        string caption = "", dmgText = "", dmgDetail = "", threat = "", boardText = "", handText = "", hpText = "", missing = "";
        double ratio = 0;
        if (d != null && set.DamagePrediction)
        {
            caption = d.ForNextTurn ? "Dano total no próximo turno" : "Dano total neste turno";
            dmgText = d.Potential > d.Guaranteed ? $"{d.Guaranteed}–{d.Potential}" : d.Guaranteed.ToString();
            boardText = d.BoardDamage.ToString();
            handText = Math.Max(0, d.Guaranteed - d.BoardDamage).ToString();
            hpText = d.OpponentHealth.ToString();
            missing = d.IsLethal ? "LETAL" : d.OpponentHealth > d.Guaranteed ? $"faltam {d.OpponentHealth - d.Guaranteed}" : "";
            dmgDetail = string.Join(" · ", new[]
            {
                d.TauntsBlock ? "Provocar bloqueia os ataques" : "",
                d.OpponentSecrets > 0 ? $"{d.OpponentSecrets} segredo(s) podem atrapalhar" : "",
                d.OpponentImmune ? "herói inimigo Imune" : "",
            }.Where(x => x.Length > 0));
            ratio = d.OpponentHealth > 0 ? Math.Min(1, (double)d.Guaranteed / d.OpponentHealth) : 0;
        }
        if (d != null && set.ShowOpponentThreat)
            threat = d.ForNextTurn ? $"Campo do oponente: {d.OpponentThreat} de dano agora · sua vida {d.MyHealth}"
                                   : $"Oponente ameaça {d.OpponentThreat} de dano no próximo turno · sua vida {d.MyHealth}";

        var sugg = s.Suggestions.Take(5).Select(x => x.Kind switch
        {
            SuggestionKind.Lethal => new SuggestionRow("Target24", x.Title, set.ShowLethalSteps ? x.Detail : "", B("Accent"), B("Accent")),
            SuggestionKind.Danger => new SuggestionRow("Warning24", x.Title, x.Detail, B("Bad"), B("Bad")),
            SuggestionKind.Trade => new SuggestionRow("ArrowSwap24", x.Title, x.Detail, B("Secondary"), B("Line")),
            SuggestionKind.Play => new SuggestionRow("Play24", x.Title, x.Detail, B("Secondary"), B("Line")),
            SuggestionKind.HeroPower => new SuggestionRow("Flash24", x.Title, x.Detail, B("Secondary"), B("Line")),
            SuggestionKind.Mulligan => new SuggestionRow("ArrowRepeatAll24", x.Title, x.Detail, B("Secondary"), B("Line")),
            SuggestionKind.Locked => new SuggestionRow("LockClosed24", x.Title, x.Detail, B("Secondary"), B("Line")),
            _ => new SuggestionRow("Info24", x.Title, x.Detail, B("Muted"), B("Line")),
        }).ToList();

        return new OverlayViewModel
        {
            Visible = true,
            ShowMyDeck = set.ShowMyDeck,
            ShowOpponent = set.ShowOpponentPanel,
            ShowDamage = set.DamagePrediction && d != null,
            ShowThreat = threat.Length > 0,
            ShowAssistant = (set.DamagePrediction && d != null) || sugg.Count > 0 || threat.Length > 0,
            DeckTitle = hasDeck ? s.DeckName : "Cartas compradas",
            DeckSubtitle = $"{s.DeckSize} no deck · {s.MyHandCount} na mão",
            DeckAddedNote = s.UnknownAddedToDeck > 0
                ? (s.UnknownAddedToDeck == 1 ? "+1 carta adicionada que você ainda não viu" : $"+{s.UnknownAddedToDeck} cartas adicionadas que você ainda não viu")
                : "",
            MyCards = cards,
            DeckClass = s.MyClass,
            DeckCount = s.DeckSize.ToString(),
            HandCount = s.MyHandCount.ToString(),
            OppHandCount = s.OpponentHand.Count.ToString(),
            OppDeckCount = s.OpponentDeckSize.ToString(),
            OppClass = s.OpponentClass,
            OppTitle = ClassInfo.Name(s.OpponentClass) + (s.OpponentName.StartsWith("UNKNOWN") || s.OpponentName.Length == 0 ? "" : " · " + s.OpponentName.Split('#')[0]),
            OppSubtitle = $"{s.OpponentHand.Count} na mão · {s.OpponentDeckSize} no deck",
            OppHand = hand,
            OppMarkers = markers,
            ShowMarkers = set.OpponentHandMarkers,
            OppPlayed = played,
            PredTitle = s.OpponentPrediction is { } pr
                ? $"Parece o deck de {pr.LastSeen.LocalDateTime:dd/MM} ({pr.Common} de {pr.SeenNow} cartas iguais" + (pr.Matches > 1 ? $", visto {pr.Matches}x)" : ")")
                : "",
            PredCards = s.OpponentPrediction?.Upcoming.Select(u => CardRow.From(u.Card, u.Count, u.Count, dimWhenEmpty: false)).ToList() ?? [],
            Secrets = string.Join("\n", s.OpponentSecrets.Select(x =>
                x.Known != null ? $"Segredo {x.Index}: {x.Known.Name}"
                : $"Segredo {x.Index}: " + (x.Possible.Count == 0 ? "?" : string.Join(", ", x.Possible.Take(8).Select(c => c.Name))
                  + (x.Possible.Count > 8 ? $" +{x.Possible.Count - 8}" : ""))
                  + (x.RuledOutCount > 0 ? $"  ({x.RuledOutCount} descartado(s))" : ""))),
            DamageCaption = caption, DamageText = dmgText, DamageDetail = dmgDetail, DamageRatio = ratio,
            BoardDamageText = boardText, HandDamageText = handText, HealthText = hpText, MissingText = missing,
            Lethal = set.DamagePrediction && d is { IsLethal: true } && !d.ForNextTurn,
            MaybeLethal = set.DamagePrediction && d is { MaybeLethal: true } && !d.ForNextTurn,
            ThreatText = threat, InDanger = d is { InDanger: true } && set.ShowOpponentThreat,
            Suggestions = sugg,
            TurnText = s.Mulligan ? "Mulligan" : $"Turno {s.Turn}" + (s.MyTurn ? " · sua vez" : " · vez do oponente"),
        };
    }
}

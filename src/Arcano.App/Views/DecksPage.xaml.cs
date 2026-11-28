using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Arcano.Core;
using Arcano.Core.Decks;
using Arcano.Core.Tracking;

namespace Arcano.App.Views;

public sealed record DeckItem(Deck Deck, string Name, string HeroClass, string Subtitle, string WinRate);
public sealed record CurveBar(string Label, int Count, double Height);
public sealed record LegendItem(string Name, System.Windows.Media.Brush Brush, string Count);
public sealed record ClassBar(string Name, System.Windows.Media.Brush Brush, string Detail, GridLength FillWidth, GridLength RestWidth);
public sealed record RecentRow(string Initial, System.Windows.Media.Brush Brush, string Versus, string Mode, string ResultText,
    System.Windows.Media.Brush ResultBrush, string Ago, OpponentDecks.Export? Export)
{
    public bool CanCopy => Export != null;
    public string CopyLabel => Export == null ? "Sem cartas" : $"Copiar deck ({Export.Known}/30)";
    public string CopyTip => Export == null ? "O oponente não mostrou cartas do deck nesta partida."
        : string.Join(Environment.NewLine, Export.Cards.Select(c => $"{c.Count}x ({c.Card.Cost}) {c.Card.Name}"));
}

public partial class DecksPage : IRefreshable
{
    readonly Tracker _t;

    public DecksPage(Tracker t)
    {
        _t = t;
        InitializeComponent();
        t.Decks.Changed += () => Dispatcher.BeginInvoke(Refresh);
    }

    public void Refresh()
    {
        var selected = (List.SelectedItem as DeckItem)?.Deck;
        var items = _t.Decks.Decks.Where(d => !d.Archived).OrderByDescending(d => d.LastSeen).Select(d =>
        {
            var games = _t.Stats.Games.Where(g => (d.HearthstoneId != 0 && g.DeckId == d.HearthstoneId) || (g.DeckId == 0 && g.DeckName == d.Name)).ToList();
            var (w, l, r) = StatsStore.Summary(games);
            var fmt = d.Format switch { "Standard" => "Padrão", "Wild" => "Livre", "Twist" => "Twist", "Classic" => "Clássico", _ => d.Format };
            return new DeckItem(d, d.Name, d.HeroClass, $"{ClassInfo.Name(d.HeroClass)} · {fmt}", w + l > 0 ? $"{r * 100:0}%" : "");
        }).ToList();
        List.ItemsSource = items;
        if (selected != null) List.SelectedItem = items.FirstOrDefault(i => i.Deck == selected);
        else if (items.Count > 0) List.SelectedIndex = 0;
    }

    void List_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowDeck((List.SelectedItem as DeckItem)?.Deck);

    void ShowDeck(Deck? d)
    {
        Empty.Visibility = d == null ? Visibility.Visible : Visibility.Collapsed;
        Detail.Visibility = d == null ? Visibility.Collapsed : Visibility.Visible;
        CopyMsg.Text = "";
        if (d == null) return;
        var cards = d.Resolve(_t.Cards).ToList();
        DeckName.Text = d.Name;
        DeckName.Foreground = ClassInfo.Brush(d.HeroClass);
        var dust = cards.Sum(c => c.Count * (c.Card.Rarity switch { "COMMON" => 40, "RARE" => 100, "EPIC" => 400, "LEGENDARY" => 1600, _ => 0 }));
        DeckInfo.Text = $"{ClassInfo.Name(d.HeroClass)} · {d.CardCount} cartas · custo para criar: {dust:N0} de pó";
        Cards.ItemsSource = cards.Select(c => CardRow.From(c.Card, c.Count, c.Count)).ToList();

        var buckets = new int[8];
        foreach (var (c, n) in cards) buckets[Math.Min(7, c.Cost)] += n;
        var max = Math.Max(1, buckets.Max());
        Curve.ItemsSource = buckets.Select((n, i) => new CurveBar(i == 7 ? "7+" : i.ToString(), n, 4 + 56.0 * n / max)).ToList();

        int minions = cards.Where(c => c.Card.IsMinion).Sum(c => c.Count), spells = cards.Where(c => c.Card.IsSpell).Sum(c => c.Count);
        DeckTypes.Text = $"{Plural(minions, "lacaio", "lacaios")} · {Plural(spells, "feitiço", "feitiços")} · {Plural(d.CardCount - minions - spells, "outra", "outras")}";
        var games = _t.Stats.Games.Where(g => (d.HearthstoneId != 0 && g.DeckId == d.HearthstoneId) || (g.DeckId == 0 && g.DeckName == d.Name)).ToList();
        var (w, l, r) = StatsStore.Summary(games);
        DeckWin.Text = w + l > 0 ? $"{r * 100:0}%" : "—";
        DeckWinDetail.Text = w + l > 0 ? $"{w} vitórias · {l} derrotas" : "Ainda sem partidas com este deck";
        ShowStats(games);
    }

    void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (CardsPane == null || StatsPane == null) return;
        bool stats = TabStats.IsChecked == true;
        CardsPane.Visibility = stats ? Visibility.Collapsed : Visibility.Visible;
        StatsPane.Visibility = stats ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Opponents faced (pie), overall win rate (ring), win rate per class (bars) and the latest games.</summary>
    void ShowStats(List<GameRecord> games)
    {
        var res = Application.Current.Resources;
        var decided = games.Where(g => g.Result is GameResult.Win or GameResult.Loss).ToList();
        NoStats.Visibility = games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        StatsBody.Visibility = games.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (games.Count == 0) return;

        var byClass = games.Where(g => g.OpponentClass.Length > 0).GroupBy(g => g.OpponentClass)
                           .OrderByDescending(gr => gr.Count()).ToList();
        OppPie.Slices = byClass.Select(gr => new PieSlice(gr.Count(), ClassInfo.Color(gr.Key), ClassInfo.Name(gr.Key))).ToList();
        Legend.ItemsSource = byClass.Select(gr => new LegendItem(ClassInfo.Name(gr.Key), ClassInfo.Brush(gr.Key), gr.Count().ToString())).ToList();

        var (w, l, r) = StatsStore.Summary(decided);
        WinRing.Slices = w + l == 0 ? [] :
        [
            new PieSlice(w, ((SolidColorBrush)res["Good"]).Color, "V"),
            new PieSlice(l, Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF), "D"),
        ];
        RingPct.Text = w + l > 0 ? $"{r * 100:0}%" : "—";
        WinsN.Text = w.ToString();
        LossesN.Text = l.ToString();

        ClassBars.ItemsSource = byClass.Select(gr =>
        {
            var (cw, cl, cr) = StatsStore.Summary(gr);
            double rate = cw + cl > 0 ? cr : 0;
            return new ClassBar(ClassInfo.Name(gr.Key), ClassInfo.Brush(gr.Key),
                cw + cl > 0 ? $"{cr * 100:0}% · {cw}V {cl}D" : "sem resultado",
                new GridLength(Math.Max(rate, 0.0001), GridUnitType.Star), new GridLength(Math.Max(1 - rate, 0.0001), GridUnitType.Star));
        }).OrderByDescending(b => b.FillWidth.Value).ToList();

        CopyDeckMsg.Text = "";
        RecentGames.ItemsSource = games.OrderByDescending(g => g.End).Take(10).Select(g =>
        {
            var row = GameRow.From(g);
            var cls = ClassInfo.Name(g.OpponentClass);
            return new RecentRow(cls.Length > 0 ? cls[..1] : "?", ClassInfo.Brush(g.OpponentClass), $"vs. {cls}",
                row.Subtitle.Split(" · ")[0], row.ResultText, row.ResultBrush, Ago(g.End), OpponentDecks.Build(g, _t.Cards));
        }).ToList();
    }

    void CopyOpponent_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not OpponentDecks.Export export) return;
        try
        {
            Clipboard.SetText(export.Text);
            CopyDeckMsg.Text = $"Copiado: {export.Known} cartas. Cole no Hearthstone em Coleção → Novo deck.";
        }
        catch { CopyDeckMsg.Text = "Não consegui usar a área de transferência; tente de novo."; }
    }

    static string Ago(DateTimeOffset when)
    {
        var days = (int)(DateTimeOffset.Now.Date - when.LocalDateTime.Date).TotalDays;
        return days switch { <= 0 => "hoje", 1 => "ontem", _ => $"{days} dias atrás" };
    }

    static string Plural(int n, string one, string many) => $"{n} {(n == 1 ? one : many)}";

    void Import_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var text = ImportBox.Text ?? "";
            var code = DeckCode.ExtractCode(text) ?? throw new FormatException("Não achei um código de deck no texto.");
            var nameLine = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith("###"));
            var deck = Deck.FromCode(code, nameLine?.TrimStart('#', ' ') ?? "Deck importado", _t.Cards);
            if (deck.Name == "Deck importado") deck.Name = $"{ClassInfo.Name(deck.HeroClass)} importado";
            _t.Decks.AddOrUpdate(deck);
            ImportBox.Text = "";
            ImportMsg.Text = $"\"{deck.Name}\" importado.";
        }
        catch (Exception ex) { ImportMsg.Text = ex.Message; }
    }

    void Use_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is DeckItem i) { _t.SetActiveDeck(i.Deck); CopyMsg.Text = "O overlay agora acompanha este deck."; }
    }

    void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not DeckItem i) return;
        try { Clipboard.SetText($"### {i.Deck.Name}\n{i.Deck.Code}\n"); CopyMsg.Text = "Código copiado. No Hearthstone: Coleção → Novo deck → colar."; }
        catch { CopyMsg.Text = "Não consegui usar a área de transferência; tente de novo."; }
    }

    void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not DeckItem i) return;
        if (MessageBox.Show($"Remover \"{i.Deck.Name}\" do Arcano? O deck continua no seu Hearthstone.", "Arcano",
                MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
        {
            // Archived instead of deleted, so the game's deck list doesn't bring it back.
            i.Deck.Archived = true;
            _t.Decks.Save();
            Refresh();
        }
    }
}

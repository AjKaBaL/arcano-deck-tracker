using System.Windows;
using System.Windows.Media;
using Arcano.App.Overlay;
using Arcano.Core;
using Arcano.Core.Tracking;

namespace Arcano.App.Views;

public sealed record GameRow(string Title, string Subtitle, string ResultText, Brush ResultBrush)
{
    public static GameRow From(GameRecord g)
    {
        var res = Application.Current.Resources;
        var (text, brush) = g.Result switch
        {
            GameResult.Win => ("Vitória", (Brush)res["Good"]),
            GameResult.Loss => ("Derrota", (Brush)res["Bad"]),
            GameResult.Tie => ("Empate", (Brush)res["Warn"]),
            _ => ("—", (Brush)res["Muted"]),
        };
        var mode = g.GameType switch
        {
            "GT_RANKED" => "Ranqueada", "GT_CASUAL" => "Casual", "GT_ARENA" => "Arena", "GT_TAVERNBRAWL" => "Taberna",
            "GT_VS_FRIEND" => "Amistosa", "GT_VS_AI" => "Contra IA", _ => g.GameType.Replace("GT_", ""),
        };
        var deck = g.DeckName.Length > 0 ? g.DeckName : ClassInfo.Name(g.MyClass);
        return new GameRow($"{deck} vs {ClassInfo.Name(g.OpponentClass)}",
            $"{mode} · {g.Turns} turnos · {g.End.LocalDateTime:dd/MM HH:mm}", text, brush);
    }
}

public partial class DashboardPage : IRefreshable
{
    readonly Tracker _t;

    public DashboardPage(Tracker t)
    {
        _t = t;
        InitializeComponent();
        t.SnapshotChanged += _ => Dispatcher.BeginInvoke(RefreshLive);
        t.Stats.Changed += () => Dispatcher.BeginInvoke(Refresh);
        t.Cards.Changed += () => Dispatcher.BeginInvoke(Refresh);
    }

    public void Refresh()
    {
        var games = _t.Stats.Games;
        var (w, l, rate) = StatsStore.Summary(games);
        WinRate.Text = w + l > 0 ? $"{rate * 100:0}%" : "—";
        WinLoss.Text = $"{w} vitórias · {l} derrotas";
        var today = games.Where(g => g.End.LocalDateTime.Date == DateTime.Today).ToList();
        var (tw, tl, _) = StatsStore.Summary(today);
        Today.Text = today.Count.ToString();
        TodayDetail.Text = $"{tw}V · {tl}D";
        DeckCount.Text = _t.Decks.Decks.Count(d => !d.Archived).ToString();
        CardCount.Text = _t.Cards.Count.ToString("N0");
        CardVersion.Text = _t.Cards.Version != null ? $"dados de {_t.Cards.Version}" : "baixando…";

        var recent = games.OrderByDescending(g => g.End).Take(7).Select(GameRow.From).ToList();
        Recent.ItemsSource = recent;
        NoRecent.Visibility = recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var problems = new List<string>();
        if (_t.InstallDir == null) problems.Add("Não encontrei o Hearthstone. Abra o jogo uma vez ou escolha a pasta em Configurações → Geral.");
        if (_t.LogConfigChanged) problems.Add("Ativei os registros que o Hearthstone precisa escrever. Se o jogo já estava aberto, feche e abra de novo uma vez.");
        if (_t.Cards.Count == 0) problems.Add("Baixando os dados das cartas pela primeira vez (precisa de internet)…");
        Problems.ItemsSource = problems;
        RefreshLive();
    }

    void RefreshLive()
    {
        var s = _t.Snapshot;
        LiveGame.Visibility = s.InGame ? Visibility.Visible : Visibility.Collapsed;
        NoGame.Visibility = s.InGame ? Visibility.Collapsed : Visibility.Visible;
        if (!s.InGame) { LiveTurn.Text = ""; return; }
        var vm = OverlayViewModel.Build(s, _t.Settings.WithOverlayForced());
        LiveTurn.Text = vm.TurnText;
        MyClass.Text = ClassInfo.Name(s.MyClass); MyClass.Foreground = ClassInfo.Brush(s.MyClass);
        OppClass.Text = ClassInfo.Name(s.OpponentClass); OppClass.Foreground = ClassInfo.Brush(s.OpponentClass);
        MyHp.Text = $"{s.MyHealth} de vida · {s.Mana}/{s.MaxMana} mana";
        OppHp.Text = $"{s.OpponentHealth} de vida · {s.OpponentHand.Count} cartas na mão";
        DamageBox.Visibility = vm.ShowDamage ? Visibility.Visible : Visibility.Collapsed;
        DamageCaption.Text = vm.DamageCaption;
        DamageValue.Text = vm.DamageText;
        DamageValue.Foreground = (Brush)FindResource(vm.Lethal ? "Gold" : "Text");
        DamageOf.Text = $"/ {vm.HealthText}";
        DamageMissing.Text = vm.Lethal ? "" : vm.MissingText;
        LethalBadge.Visibility = vm.Lethal ? Visibility.Visible : Visibility.Collapsed;
        DamageBox.BorderBrush = vm.Lethal ? (Brush)FindResource("Gold") : new SolidColorBrush(Color.FromArgb(0x44, 0x9B, 0x7B, 0xFF));
        BoardDmg.Text = vm.BoardDamageText;
        HandDmg.Text = vm.HandDamageText;
        DamageDetail.Text = vm.DamageDetail;
        DamageDetail.Visibility = vm.DamageDetail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var barWidth = DamageBox.ActualWidth > 0 ? DamageBox.ActualWidth - 36 : 380;
        DamageBar.Width = Math.Max(0, barWidth * vm.DamageRatio);
        Suggestions.ItemsSource = vm.Suggestions;
    }
}

static class SettingsExt
{
    /// <summary>The home screen shows the assistant even when the in-game overlay is switched off.</summary>
    public static Core.Settings.AppSettings WithOverlayForced(this Core.Settings.AppSettings s)
    {
        if (s.OverlayEnabled) return s;
        var json = System.Text.Json.JsonSerializer.Serialize(s);
        var copy = System.Text.Json.JsonSerializer.Deserialize<Core.Settings.AppSettings>(json)!;
        copy.OverlayEnabled = true;
        return copy;
    }
}

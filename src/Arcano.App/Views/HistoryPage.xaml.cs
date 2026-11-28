using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Arcano.Core;
using Arcano.Core.Tracking;

namespace Arcano.App.Views;

public sealed record ClassStat(string Name, Brush Brush, string Detail, double Width);

public partial class HistoryPage : IRefreshable
{
    readonly Tracker _t;

    public HistoryPage(Tracker t)
    {
        _t = t;
        InitializeComponent();
        t.Stats.Changed += () => Dispatcher.BeginInvoke(Refresh);
    }

    void Filter_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) Refresh(); }

    public void Refresh()
    {
        var mode = (Filter.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        var games = _t.Stats.Games.Where(g => mode == "" || g.GameType == mode).OrderByDescending(g => g.End).ToList();
        var (w, l, r) = StatsStore.Summary(games);
        Rate.Text = w + l > 0 ? $"{r * 100:0}%" : "—";
        Total.Text = $"{games.Count}";
        Avg.Text = games.Count > 0 ? $"{games.Average(g => g.Duration.TotalMinutes):0} min" : "—";
        Games.ItemsSource = games.Take(300).Select(GameRow.From).ToList();
        NoGames.Visibility = games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        ByClass.ItemsSource = ClassInfo.All.Select(c =>
        {
            var vs = games.Where(g => g.OpponentClass == c).ToList();
            var (cw, cl, cr) = StatsStore.Summary(vs);
            return new ClassStat(ClassInfo.Name(c), ClassInfo.Brush(c),
                cw + cl > 0 ? $"{cr * 100:0}% · {cw}V {cl}D" : "sem partidas", cw + cl > 0 ? Math.Max(4, 270 * cr) : 0);
        }).OrderByDescending(x => x.Width).ToList();
    }

    void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Apagar todo o histórico de partidas? Isso não pode ser desfeito.", "Arcano",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes)
            _t.Stats.Clear();
    }
}

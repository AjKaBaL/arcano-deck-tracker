using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using Arcano.Core;
using Arcano.Core.Cards;
using Arcano.Core.Updates;

namespace Arcano.App.Views;

public sealed record NewsGroup(string Header, Brush Brush, List<CardChange> Rows);
public sealed record NewsView(string Source, string Title, string When, string Notes, string Url, List<NewsGroup> Groups);

public partial class NewsPage : IRefreshable
{
    readonly Tracker _t;

    public NewsPage(Tracker t)
    {
        _t = t;
        InitializeComponent();
        t.NewsChanged += () => Dispatcher.BeginInvoke(Refresh);
        t.Cards.Changed += () => Dispatcher.BeginInvoke(Refresh);
    }

    public void Refresh()
    {
        CardsInfo.Text = _t.Cards.Count > 0 ? $"{_t.Cards.Count:N0} cartas · {_t.Cards.Version}" : "ainda não baixados";
        LastCheck.Text = _t.Cards.LastUpdated?.LocalDateTime.ToString("dd/MM HH:mm") ?? "—";
        var installed = UpstreamWatcher.InstalledVersion();
        Upstream.Text = (installed != null ? $"instalado {installed}" : "não instalado")
                        + (_t.Settings.LastSeenTrackerRelease != null ? $" · última {_t.Settings.LastSeenTrackerRelease}" : "");
        var res = Application.Current.Resources;
        var items = _t.News.Select(n => new NewsView(n.Source, n.Title, n.When.LocalDateTime.ToString("dd/MM/yyyy"), n.Notes, n.Url,
            n.Cards.GroupBy(c => c.Kind).OrderBy(g => g.Key).Select(g => new NewsGroup(
                g.Key switch
                {
                    CardChangeKind.Added => $"CARTAS NOVAS ({g.Count()})",
                    CardChangeKind.Buffed => $"MELHORADAS ({g.Count()})",
                    CardChangeKind.Nerfed => $"ENFRAQUECIDAS ({g.Count()})",
                    CardChangeKind.Removed => $"REMOVIDAS ({g.Count()})",
                    _ => $"ALTERADAS ({g.Count()})",
                },
                (Brush)res[g.Key switch { CardChangeKind.Added => "Accent", CardChangeKind.Buffed => "Good", CardChangeKind.Nerfed => "Bad", _ => "Warn" }],
                g.Take(60).ToList())).ToList())).ToList();
        Items.ItemsSource = items;
        NoNews.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    async void Check_Click(object sender, RoutedEventArgs e)
    {
        CheckBtn.IsEnabled = false;
        try { await _t.CheckUpdatesAsync(true); } finally { CheckBtn.IsEnabled = true; Refresh(); }
    }

    void Link_Navigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
        e.Handled = true;
    }
}

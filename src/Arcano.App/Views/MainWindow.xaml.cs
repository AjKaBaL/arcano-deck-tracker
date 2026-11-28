using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Arcano.Core;
using Arcano.Core.Logs;

namespace Arcano.App.Views;

public partial class MainWindow
{
    readonly Tracker _t;
    readonly Dictionary<string, Func<UserControl>> _factories;
    readonly Dictionary<string, UserControl> _pages = new();
    readonly DispatcherTimer _status = new() { Interval = TimeSpan.FromSeconds(2) };
    int _seenNews;

    public MainWindow(Tracker t)
    {
        _t = t;
        InitializeComponent();
        _seenNews = t.News.Count;
        _factories = new()
        {
            ["home"] = () => new DashboardPage(t),
            ["decks"] = () => new DecksPage(t),
            ["history"] = () => new HistoryPage(t),
            ["news"] = () => new NewsPage(t),
            ["settings"] = () => new SettingsPage(t),
        };
        Show("home");
        t.Status += msg => Dispatcher.BeginInvoke(() => StatusLine.Text = msg);
        t.NewsChanged += () => Dispatcher.BeginInvoke(UpdateBadge);
        _status.Tick += (_, _) => UpdateGameStatus();
        _status.Start();
        UpdateGameStatus();
    }

    public void Show(string key)
    {
        if (!_pages.TryGetValue(key, out var page)) _pages[key] = page = _factories[key]();
        Host.Content = page;
        if (page is IRefreshable r) r.Refresh();
        if (key == "news") { _seenNews = _t.News.Count; UpdateBadge(); }
        foreach (RadioButton rb in Nav.Children) if ((string)rb.Tag == key && rb.IsChecked != true) rb.IsChecked = true;
    }

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized || _factories == null) return;
        if (sender is RadioButton { Tag: string key }) Show(key);
    }

    void UpdateBadge()
    {
        var n = _t.News.Count - _seenNews;
        NewsBadge.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        NewsCount.Text = n.ToString();
    }

    void UpdateGameStatus()
    {
        var running = HearthstonePaths.IsGameRunning();
        var snap = _t.Snapshot;
        GameDot.Fill = (System.Windows.Media.Brush)FindResource(snap.InGame ? "Good" : running ? "Accent" : "Muted");
        GameStatus.Text = snap.InGame ? $"Em partida · turno {snap.Turn}" : running ? "Hearthstone aberto" : "Hearthstone fechado";
    }
}

public interface IRefreshable { void Refresh(); }

using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Arcano.App.Overlay;
using Arcano.App.Views;
using Arcano.Core;

namespace Arcano.App;

public partial class App
{
    Tracker? _tracker;
    OverlayWindow? _overlay;
    MainWindow? _main;
    Mutex? _single;
    readonly DispatcherTimer _refreshImages = new() { Interval = TimeSpan.FromMilliseconds(400) };
    MatchSnapshot _lastSnap = MatchSnapshot.Empty;
    bool _snapQueued;

    /// <summary>Test runs keep every window off screen, unfocused and out of the taskbar.</summary>
    public static bool Hidden => Environment.GetEnvironmentVariable("ARCANO_TEST_HIDDEN") == "1";

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Our violet accent instead of the Windows accent colour.
        Wpf.Ui.Appearance.ApplicationAccentColorManager.Apply(Color.FromRgb(0x9B, 0x7B, 0xFF), Wpf.Ui.Appearance.ApplicationTheme.Dark);
        var args = e.Args;
        var shotDir = ArgValue(args, "--screenshots");

        if (shotDir == null)
        {
            _single = new Mutex(true, "Arcano.DeckTracker.Single", out var first);
            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Arcano.DeckTracker.Show");
            if (!first)
            {
                // Already running (maybe only in the tray): bring that window up instead.
                _showSignal.Set();
                Shutdown();
                return;
            }
            var signal = _showSignal;
            new Thread(() => { while (signal.WaitOne()) Dispatcher.BeginInvoke(ShowMain); }) { IsBackground = true }.Start();
        }

        _tracker = new Tracker();
        ImageCache.Dir = Path.Combine(_tracker.DataDir, "tiles");
        ImageCache.Loaded += _ => Dispatcher.BeginInvoke(() => { _refreshImages.Stop(); _refreshImages.Start(); });
        _refreshImages.Tick += (_, _) => { _refreshImages.Stop(); RefreshImages(); };

        _main = new MainWindow(_tracker);
        _overlay = new OverlayWindow();
        _tracker.SnapshotChanged += s => { _lastSnap = s; QueueOverlay(); };
        SettingsPage.SettingsSaved += () => QueueOverlay();

        if (shotDir != null)
        {
            await RunScreenshots(shotDir, args);
            Shutdown();
            return;
        }

        var set = _tracker.Settings;
        // Closing/minimizing hides to the tray when that option is on; otherwise closing quits.
        _main.Closing += (_, ce) =>
        {
            if (_exiting) return;
            if (set.RunInTray && _tray != null) { ce.Cancel = true; _main.Hide(); _tray.ShowRunningHint(); }
            else { ce.Cancel = true; ExitApp(); }
        };
        _main.StateChanged += (_, _) =>
        {
            if (_main.WindowState == WindowState.Minimized && set.RunInTray && _tray != null) { _main.Hide(); _tray.ShowRunningHint(); }
        };
        SettingsPage.SettingsSaved += ApplyAppSettings;

        if (Hidden) PlaceOffscreen(_main);
        else
        {
            _tray = new TrayIcon(set.OverlayEnabled);
            _tray.OpenRequested += ShowMain;
            _tray.ExitRequested += ExitApp;
            _tray.OverlayToggled += on => { set.OverlayEnabled = on; _tracker.SaveSettings(); QueueOverlay(); };
            StartupRegistration.Apply(set.StartWithWindows);
            _tray.EditRequested += () => SetEditMode(!(_overlay?.EditMode ?? false));
            _hotkey = new GlobalHotkey(_main, 'A', ToggleOverlay);
            _hotkey.SetEnabled(set.OverlayHotkey);
            _editHotkey = new GlobalHotkey(_main, 'E', () => SetEditMode(!(_overlay?.EditMode ?? false)));
            _editHotkey.SetEnabled(set.OverlayHotkey);
            _overlay.PositionsChanged += () => _tracker.SaveSettings();
            _overlay.EditFinished += () => SetEditMode(false);
            SettingsPage.EditPositionsRequested += () => SetEditMode(true);
        }

        bool startHidden = args.Contains("--tray") || set.StartMinimized;
        if (startHidden && set.RunInTray && _tray != null) { /* stay in the tray */ }
        else
        {
            if (startHidden) _main.WindowState = WindowState.Minimized;
            _main.Show();
        }
        if (!Hidden) _overlay.Start();
        _tracker.Start();
    }

    TrayIcon? _tray;
    GlobalHotkey? _hotkey, _editHotkey;

    /// <summary>Lets the panels be dragged; outside a match the overlay shows example content to move around.</summary>
    void SetEditMode(bool on)
    {
        if (_overlay == null || _tracker == null) return;
        _overlay.SetEditMode(on);
        if (!on) _tracker.SaveSettings();
        UpdateOverlay();
    }

    void ToggleOverlay()
    {
        if (_tracker == null) return;
        var set = _tracker.Settings;
        set.OverlayEnabled = !set.OverlayEnabled;
        _tracker.SaveSettings();
        _tray?.SetOverlay(set.OverlayEnabled);
        QueueOverlay();
    }
    EventWaitHandle? _showSignal;
    bool _exiting;

    void ShowMain()
    {
        if (_main == null || _exiting) return;
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    void ApplyAppSettings()
    {
        if (_tracker == null || Hidden) return;
        StartupRegistration.Apply(_tracker.Settings.StartWithWindows);
        _hotkey?.SetEnabled(_tracker.Settings.OverlayHotkey);
        _editHotkey?.SetEnabled(_tracker.Settings.OverlayHotkey);
        _tray?.SetOverlay(_tracker.Settings.OverlayEnabled);
    }

    void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        _hotkey?.Dispose();
        _editHotkey?.Dispose();
        _tray?.Dispose();
        _overlay?.Close();
        _main?.Close();
        _tracker?.Dispose();
        Shutdown();
    }

    static void PlaceOffscreen(Window w)
    {
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = -32000; w.Top = -32000;
        w.ShowInTaskbar = false;
        w.ShowActivated = false;
    }

    void QueueOverlay()
    {
        if (_snapQueued) return;
        _snapQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _snapQueued = false;
            UpdateOverlay();
        });
    }

    void UpdateOverlay()
    {
        if (_overlay == null || _tracker == null) return;
        var set = _tracker.Settings;
        _overlay.UserScale = set.OverlayScale;
        _overlay.Settings = set;
        _overlay.Root.Opacity = set.OverlayOpacity;
        if (!_overlay.FollowGame) _overlay.ApplyScale(_overlay.Width, _overlay.Height);
        var vm = OverlayViewModel.Build(_lastSnap, set);
        if (_overlay.EditMode && !vm.Visible) vm = OverlayViewModel.Sample(_tracker.Cards, set);
        _overlay.SetModel(vm);
    }

    void RefreshImages()
    {
        if (_overlay?.DataContext is OverlayViewModel vm) { _overlay.DataContext = null; _overlay.SetModel(vm); }
        if (_main?.Host.Content is IRefreshable r) r.Refresh();
    }

    // ---------------------------------------------------------------- screenshots (for design review/tests)
    async Task RunScreenshots(string dir, string[] args)
    {
        Directory.CreateDirectory(dir);
        var t = _tracker!;
        var demoLog = ArgValue(args, "--demo-log");
        var demoDecks = ArgValue(args, "--demo-decks");
        int demoTurn = int.TryParse(ArgValue(args, "--demo-turn"), out var dt) ? dt : 10;
        if (demoDecks != null) foreach (var l in File.ReadLines(demoDecks)) t.Logs.Decks.Feed(l);
        if (demoLog != null)
        {
            bool inOptions = false;
            foreach (var l in File.ReadLines(demoLog))
            {
                var g = t.Logs.Power.Game;
                bool ready = g != null && g.Turn >= demoTurn && g.LocalPlayerId != 0 && !g.IsOver;
                // Stop right after a complete list of valid moves, like a live read would see it.
                if (ready && inOptions && !l.Contains("DebugPrintOptions")) break;
                t.Logs.Power.Feed(l);
                inOptions = ready && l.Contains("DebugPrintOptions");
            }
            t.Recompute();
        }
        PlaceOffscreen(_main!);
        _main!.Show();
        foreach (var page in new[] { "home", "decks", "history", "news", "settings" })
        {
            _main.Show(page);
            await Settle(2500);
            Save(_main, Path.Combine(dir, $"page-{page}.png"));
        }

        _main.Show("decks");
        if (_main.Host.Content is DecksPage decks)
        {
            decks.TabStats.IsChecked = true;
            await Settle(1200);
            Save(_main, Path.Combine(dir, "page-decks-stats.png"));
            decks.StatsPane.ScrollToEnd();
            await Settle(600);
            Save(_main, Path.Combine(dir, "page-decks-stats-bottom.png"));
        }

        _overlay!.FollowGame = false;
        PlaceOffscreen(_overlay);
        _overlay.Width = 1920; _overlay.Height = 1080;
        _overlay.Show();
        UpdateOverlay();
        await Settle(3000);
        RefreshImages();
        await Settle(800);
        // Paint over a dark backdrop so the transparent panels are visible in the picture.
        var root = (FrameworkElement)_overlay.Content;
        var bmp = new RenderTargetBitmap(1920, 1080, 96, 96, PixelFormats.Pbgra32);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(40, 52, 70), Color.FromRgb(70, 52, 40), 45), null, new Rect(0, 0, 1920, 1080));
        }
        bmp.Render(bg);
        bmp.Render(root);
        Write(bmp, Path.Combine(dir, "overlay.png"));

        // Same overlay in "adjust positions" mode.
        _overlay.SetEditMode(true);
        UpdateOverlay();
        await Settle(800);
        var bmp2 = new RenderTargetBitmap(1920, 1080, 96, 96, PixelFormats.Pbgra32);
        bmp2.Render(bg);
        bmp2.Render(root);
        Write(bmp2, Path.Combine(dir, "overlay-edit.png"));
        _overlay.SetEditMode(false);
        _overlay.Close();
        _main.Close();
    }

    static async Task Settle(int ms)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end) { await Task.Delay(100); await Current.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); }
    }

    static void Save(Window w, string path)
    {
        var el = (FrameworkElement)w.Content;
        el.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)Math.Max(1, el.ActualWidth), (int)Math.Max(1, el.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen()) dc.DrawRectangle((Brush)Current.Resources["Bg"], null, new Rect(0, 0, el.ActualWidth, el.ActualHeight));
        bmp.Render(bg);
        bmp.Render(el);
        Write(bmp, path);
    }

    static void Write(BitmapSource bmp, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    static string? ArgValue(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}

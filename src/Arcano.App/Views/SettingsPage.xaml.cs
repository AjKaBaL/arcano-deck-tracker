using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Arcano.Core;
using Microsoft.Win32;

namespace Arcano.App.Views;

public partial class SettingsPage : IRefreshable
{
    readonly Tracker _t;
    readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(300) };
    bool _loading;

    public SettingsPage(Tracker t)
    {
        _t = t;
        InitializeComponent();
        DataContext = t.Settings;
        _save.Tick += (_, _) => { _save.Stop(); _t.SaveSettings(); SettingsSaved?.Invoke(); };
        // Any control change saves (debounced).
        AddHandler(ToggleButton.CheckedEvent, new RoutedEventHandler((_, _) => QueueSave()));
        AddHandler(ToggleButton.UncheckedEvent, new RoutedEventHandler((_, _) => QueueSave()));
        AddHandler(RangeBase.ValueChangedEvent, new RoutedPropertyChangedEventHandler<double>((_, _) => QueueSave()));
        AddHandler(Selector.SelectionChangedEvent, new SelectionChangedEventHandler((_, _) => QueueSave()));
    }

    public static event Action? SettingsSaved;
    public static event Action? EditPositionsRequested;

    void EditPositions_Click(object sender, RoutedEventArgs e) => EditPositionsRequested?.Invoke();

    void QueueSave() { if (_loading || !IsLoaded) return; _save.Stop(); _save.Start(); }

    public void Refresh()
    {
        _loading = true;
        Lang.SelectedValue = _t.Settings.CardLanguage;
        HsDir.Text = _t.Settings.HearthstoneDir ?? _t.InstallDir ?? "não encontrada";
        _loading = false;
    }

    async void Lang_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || !IsLoaded || Lang.SelectedValue is not string lang || lang == _t.Settings.CardLanguage) return;
        _t.Settings.CardLanguage = lang;
        _t.SaveSettings();
        await _t.CheckUpdatesAsync(true);
    }

    void PickDir_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Pasta onde o Hearthstone está instalado" };
        if (dlg.ShowDialog() == true)
        {
            _t.Settings.HearthstoneDir = dlg.FolderName;
            _t.SaveSettings();
            HsDir.Text = dlg.FolderName;
        }
    }

    void OpenData_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(_t.DataDir) { UseShellExecute = true }); } catch { }
    }
}

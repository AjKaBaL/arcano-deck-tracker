using System.Diagnostics;
using Forms = System.Windows.Forms;

namespace Arcano.App;

/// <summary>Icon in the notification area: the tracker keeps running there when the window is closed or minimized.</summary>
public sealed class TrayIcon : IDisposable
{
    readonly Forms.NotifyIcon _icon;
    readonly Forms.ToolStripMenuItem _overlayItem;
    bool _hintShown;

    public event Action? OpenRequested;
    public event Action<bool>? OverlayToggled;
    public event Action? ExitRequested;
    public event Action? EditRequested;

    public TrayIcon(bool overlayOn)
    {
        var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
        _icon = new Forms.NotifyIcon
        {
            Text = "Arcano Deck Tracker",
            Icon = exe != null ? System.Drawing.Icon.ExtractAssociatedIcon(exe) : System.Drawing.SystemIcons.Application,
            Visible = true,
        };
        var menu = new Forms.ContextMenuStrip();
        var open = new Forms.ToolStripMenuItem("Abrir o Arcano") { Font = new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold) };
        open.Click += (_, _) => OpenRequested?.Invoke();
        _overlayItem = new Forms.ToolStripMenuItem("Overlay no jogo") { Checked = overlayOn, CheckOnClick = true };
        _overlayItem.CheckedChanged += (_, _) => OverlayToggled?.Invoke(_overlayItem.Checked);
        var edit = new Forms.ToolStripMenuItem("Ajustar posições no jogo (Ctrl+Shift+E)");
        edit.Click += (_, _) => EditRequested?.Invoke();
        var exit = new Forms.ToolStripMenuItem("Sair do Arcano");
        exit.Click += (_, _) => ExitRequested?.Invoke();
        menu.Items.AddRange([open, _overlayItem, edit, new Forms.ToolStripSeparator(), exit]);
        _icon.ContextMenuStrip = menu;
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) OpenRequested?.Invoke(); };
    }

    public void SetOverlay(bool on) { if (_overlayItem.Checked != on) _overlayItem.Checked = on; }

    /// <summary>Tells the user once per session that closing the window didn't stop the tracker.</summary>
    public void ShowRunningHint()
    {
        if (_hintShown) return;
        _hintShown = true;
        _icon.ShowBalloonTip(4000, "O Arcano continua rodando",
            "O overlay e o registro de partidas seguem ativos. Clique no ícone aqui na bandeja para abrir.", Forms.ToolTipIcon.Info);
    }

    public void Dispose() { _icon.Visible = false; _icon.Dispose(); }
}

/// <summary>Starts Arcano with Windows through the current user's Run key (no admin rights needed).</summary>
public static class StartupRegistration
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "Arcano";

    public static void Apply(bool enabled)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key == null) return;
            var exe = Environment.ProcessPath;
            if (enabled && exe != null) key.SetValue(Name, $"\"{exe}\" --tray");
            else if (key.GetValue(Name) != null) key.DeleteValue(Name, false);
        }
        catch { /* policy may block it; the setting just won't take effect */ }
    }
}

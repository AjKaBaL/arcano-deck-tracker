using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Arcano.App;

/// <summary>System-wide Ctrl+Shift+&lt;key&gt; shortcut (works while the game has focus).</summary>
public sealed class GlobalHotkey : IDisposable
{
    const int WM_HOTKEY = 0x0312, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, int mods, int vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    readonly HwndSource _source;
    readonly Action _pressed;
    readonly int _id, _vk;
    bool _registered;

    /// <summary>Overlay on/off.</summary>
    public const string ToggleLabel = "Ctrl + Shift + A";
    /// <summary>Move panels mode.</summary>
    public const string EditLabel = "Ctrl + Shift + E";

    /// <summary>Uses the window's handle (created without showing it, so it also works from the tray).</summary>
    public GlobalHotkey(Window window, char key, Action pressed)
    {
        _pressed = pressed;
        _vk = char.ToUpperInvariant(key);
        _id = 0xA700 + _vk;
        var handle = new WindowInteropHelper(window).EnsureHandle();
        _source = HwndSource.FromHwnd(handle);
        _source.AddHook(Hook);
    }

    /// <summary>Returns false when another program already uses the shortcut.</summary>
    public bool SetEnabled(bool on)
    {
        if (on && !_registered) _registered = RegisterHotKey(_source.Handle, _id, MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, _vk);
        else if (!on && _registered) { UnregisterHotKey(_source.Handle, _id); _registered = false; }
        return _registered == on;
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == _id) { _pressed(); handled = true; }
        return IntPtr.Zero;
    }

    public void Dispose() { SetEnabled(false); _source.RemoveHook(Hook); }
}

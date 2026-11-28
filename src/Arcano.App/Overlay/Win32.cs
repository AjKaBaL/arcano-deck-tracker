using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Arcano.App.Overlay;

static class Win32
{
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;

    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }

    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);

    /// <summary>Turns click-through on (normal) or off (while panels are being moved).</summary>
    public static void SetClickThrough(IntPtr h, bool on)
    {
        var ex = GetWindowLong(h, GWL_EXSTYLE);
        ex = on ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
        SetWindowLong(h, GWL_EXSTYLE, ex);
    }

    public static void MakeClickThrough(IntPtr h)
    {
        var ex = GetWindowLong(h, GWL_EXSTYLE);
        SetWindowLong(h, GWL_EXSTYLE, ex | WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    static IntPtr _cached;
    static DateTime _cachedAt;

    public static IntPtr FindHearthstone()
    {
        if (_cached != IntPtr.Zero && DateTime.UtcNow - _cachedAt < TimeSpan.FromSeconds(5)) return _cached;
        _cached = IntPtr.Zero;
        try
        {
            foreach (var p in Process.GetProcessesByName("Hearthstone"))
                if (p.MainWindowHandle != IntPtr.Zero) { _cached = p.MainWindowHandle; break; }
        }
        catch { }
        _cachedAt = DateTime.UtcNow;
        return _cached;
    }

    /// <summary>The game's client area in physical pixels.</summary>
    public static bool ClientRect(IntPtr h, out int x, out int y, out int w, out int hgt)
    {
        x = y = w = hgt = 0;
        if (h == IntPtr.Zero || IsIconic(h) || !GetClientRect(h, out var r)) return false;
        var p = new POINT();
        ClientToScreen(h, ref p);
        x = p.X; y = p.Y; w = r.Right - r.Left; hgt = r.Bottom - r.Top;
        return w > 100 && hgt > 100;
    }
}

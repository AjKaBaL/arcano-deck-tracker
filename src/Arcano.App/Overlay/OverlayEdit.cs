using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Arcano.App.Overlay;

/// <summary>"Adjust positions" mode: the overlay takes the mouse so panels and hand badges can be dragged.</summary>
public partial class OverlayWindow
{
    public bool EditMode { get; private set; }
    /// <summary>Raised after a drag ends or positions are reset (the owner saves the settings).</summary>
    public event Action? PositionsChanged;
    /// <summary>Raised when the user leaves the mode from the overlay's own button.</summary>
    public event Action? EditFinished;

    FrameworkElement? _dragging;
    Point _dragStart;
    double _startX, _startY;

    public void SetEditMode(bool on)
    {
        EditMode = on;
        var h = new WindowInteropHelper(this).Handle;
        if (h != IntPtr.Zero) Win32.SetClickThrough(h, !on);
        EditLayer.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        EditDim.Visibility = EditLayer.Visibility;
        var accent = (Brush)FindResource("Accent");
        foreach (var p in new[] { OppPanel, AsstPanel, DeckPanel })
        {
            p.Cursor = on ? Cursors.SizeAll : null;
            if (on) { p.BorderBrush = accent; p.BorderThickness = new Thickness(2); }
            else { p.ClearValue(System.Windows.Controls.Border.BorderBrushProperty); p.ClearValue(System.Windows.Controls.Border.BorderThicknessProperty); }
        }
        if (on) { Show(); if (!App.Hidden) Activate(); }
        Follow();
        LayoutMarkers();
    }

    void ApplyPanelPositions()
    {
        var s = Settings;
        if (s == null) return;
        OppPanelMove.X = s.OppPanelX; OppPanelMove.Y = s.OppPanelY;
        AsstPanelMove.X = s.AsstPanelX; AsstPanelMove.Y = s.AsstPanelY;
        DeckPanelMove.X = s.DeckPanelX; DeckPanelMove.Y = s.DeckPanelY;
    }

    void HookDragging()
    {
        foreach (var p in new FrameworkElement[] { OppPanel, AsstPanel, DeckPanel, MarkerHandle })
        {
            p.PreviewMouseLeftButtonDown += Drag_Down;
            p.PreviewMouseMove += Drag_Move;
            p.PreviewMouseLeftButtonUp += Drag_Up;
        }
    }

    void Drag_Down(object sender, MouseButtonEventArgs e)
    {
        if (!EditMode || Settings == null) return;
        _dragging = (FrameworkElement)sender;
        _dragStart = e.GetPosition(Host);
        (_startX, _startY) = Current(_dragging);
        _dragging.CaptureMouse();
        e.Handled = true;
    }

    void Drag_Move(object sender, MouseEventArgs e)
    {
        if (_dragging == null || Settings == null) return;
        var p = e.GetPosition(Host);
        double dx = p.X - _dragStart.X, dy = p.Y - _dragStart.Y;
        var s = Settings;
        if (_dragging == MarkerHandle)
        {
            // Badges: offsets are a share of the game's height.
            double h = Host.ActualHeight > 0 ? Host.ActualHeight : Height;
            s.HandMarkerOffsetX = _startX + dx / h;
            s.HandMarkerOffsetY = _startY + dy / h;
            LayoutMarkers();
        }
        else
        {
            // Panels live inside the scaled 1080p layout: convert screen movement to layout units.
            double k = Scale.ScaleX > 0 ? Scale.ScaleX : 1;
            Set(_dragging, _startX + dx / k, _startY + dy / k);
            ApplyPanelPositions();
        }
        e.Handled = true;
    }

    void Drag_Up(object sender, MouseButtonEventArgs e)
    {
        if (_dragging == null) return;
        _dragging.ReleaseMouseCapture();
        _dragging = null;
        PositionsChanged?.Invoke();
        e.Handled = true;
    }

    (double, double) Current(FrameworkElement el)
    {
        var s = Settings!;
        if (el == OppPanel) return (s.OppPanelX, s.OppPanelY);
        if (el == AsstPanel) return (s.AsstPanelX, s.AsstPanelY);
        if (el == DeckPanel) return (s.DeckPanelX, s.DeckPanelY);
        return (s.HandMarkerOffsetX, s.HandMarkerOffsetY);
    }

    void Set(FrameworkElement el, double x, double y)
    {
        var s = Settings!;
        if (el == OppPanel) { s.OppPanelX = x; s.OppPanelY = y; }
        else if (el == AsstPanel) { s.AsstPanelX = x; s.AsstPanelY = y; }
        else if (el == DeckPanel) { s.DeckPanelX = x; s.DeckPanelY = y; }
    }

    /// <summary>Box around the hand badges that can be grabbed in edit mode.</summary>
    void PlaceMarkerHandle()
    {
        if (!EditMode || HandCanvas.Children.Count == 0) { MarkerHandle.Visibility = Visibility.Collapsed; return; }
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (FrameworkElement el in HandCanvas.Children)
        {
            el.UpdateLayout();
            var b = el.TransformToAncestor(Host).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
            minX = Math.Min(minX, b.Left); minY = Math.Min(minY, b.Top); maxX = Math.Max(maxX, b.Right); maxY = Math.Max(maxY, b.Bottom);
        }
        MarkerHandle.Visibility = Visibility.Visible;
        MarkerHandle.Margin = new Thickness(minX - 8, minY - 8, 0, 0);
        MarkerHandle.Width = Math.Max(40, maxX - minX + 16);
        MarkerHandle.Height = Math.Max(24, maxY - minY + 16);
    }

    void Reset_Click(object sender, RoutedEventArgs e)
    {
        var s = Settings;
        if (s == null) return;
        s.OppPanelX = s.OppPanelY = s.AsstPanelX = s.AsstPanelY = s.DeckPanelX = s.DeckPanelY = 0;
        s.HandMarkerOffsetX = s.HandMarkerOffsetY = 0;
        ApplyPanelPositions();
        LayoutMarkers();
        PositionsChanged?.Invoke();
    }

    void Done_Click(object sender, RoutedEventArgs e) => EditFinished?.Invoke();
}

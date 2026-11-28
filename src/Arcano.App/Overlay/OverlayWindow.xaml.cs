using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Arcano.Core.Settings;

namespace Arcano.App.Overlay;

/// <summary>Transparent, click-through window that sits on top of the game and follows its window.</summary>
public partial class OverlayWindow : Window
{
    readonly DispatcherTimer _follow = new() { Interval = TimeSpan.FromMilliseconds(250) };
    public bool FollowGame { get; set; } = true;
    public double UserScale { get; set; } = 1;
    public AppSettings? Settings { get; set; }

    public OverlayWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Win32.MakeClickThrough(new WindowInteropHelper(this).Handle);
        _follow.Tick += (_, _) => Follow();
        Host.SizeChanged += (_, _) => LayoutMarkers();
        HookDragging();
    }

    public void Start() { _follow.Start(); Follow(); }

    public void SetModel(OverlayViewModel vm)
    {
        DataContext = vm;
        DamageBar.Width = 388 * vm.DamageRatio;
        ApplyPanelScales();
        ApplyPanelPositions();
        LayoutMarkers();
    }

    // Opponent's hand geometry at 1080p, measured on the game (hand of 8, see the settings for fine-tuning):
    // card tips ~46 px apart (squeezed past ~414 px), the hand centred ~27 px left of the screen centre,
    // middle tips ~67 px from the top and the fan's edges rising (~2.9 px x distance² in card steps).
    const double MaxSpacing = 46, MaxSpan = 414, CenterOffset = -27, TipY = 67, Arc = 2.9, Tilt = 2.5;

    /// <summary>Each panel has its own size on top of the overall one.</summary>
    void ApplyPanelScales()
    {
        static double C(double v) => v is >= 0.5 and <= 2 ? v : 1;
        var set = Settings;
        OppPanelScale.ScaleX = OppPanelScale.ScaleY = C(set?.OpponentPanelScale ?? 1);
        AsstPanelScale.ScaleX = AsstPanelScale.ScaleY = C(set?.AssistantPanelScale ?? 1);
        DeckPanelScale.ScaleX = DeckPanelScale.ScaleY = C(set?.DeckPanelScale ?? 1);
    }

    /// <summary>Puts one badge on the tip of each card of the opponent's hand; called whenever the hand or the window changes.</summary>
    void LayoutMarkers()
    {
        HandCanvas.Children.Clear();
        if (DataContext is not OverlayViewModel { Visible: true, ShowMarkers: true } vm || vm.OppMarkers.Count == 0) { PlaceMarkerHandle(); return; }
        // The size the window really has (Windows may clamp it), falling back to the requested size before layout.
        double h = Host.ActualHeight > 0 ? Host.ActualHeight : Height, w = Host.ActualWidth > 0 ? Host.ActualWidth : Width, u = h / 1080.0;
        var set = Settings;
        int n = vm.OppMarkers.Count;
        double markerScale = set?.HandMarkerScale is >= 0.5 and <= 2 ? set.HandMarkerScale : 1;
        double spacing = n <= 1 ? 0 : Math.Min(MaxSpacing, MaxSpan / (n - 1)) * u * (set?.HandMarkerSpacing ?? 1);
        double cx = w / 2 + CenterOffset * u + (set?.HandMarkerOffsetX ?? 0) * h;
        double baseY = TipY * u + (set?.HandMarkerOffsetY ?? 0) * h;
        for (int i = 0; i < n; i++)
        {
            double d = i - (n - 1) / 2.0;
            var el = Marker(vm.OppMarkers[i]);
            el.RenderTransformOrigin = new Point(0.5, 0);
            el.RenderTransform = new TransformGroup
            {
                Children = { new ScaleTransform(u * markerScale, u * markerScale), new RotateTransform(-d * Tilt) },
            };
            el.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            // Scaled around its own top-centre: half the unscaled width puts that centre on the card, the notch on its tip.
            Canvas.SetLeft(el, cx + d * spacing - el.DesiredSize.Width / 2);
            Canvas.SetTop(el, baseY - Arc * u * d * d);
            HandCanvas.Children.Add(el);
        }
        PlaceMarkerHandle();
    }

    /// <summary>A capsule with a small notch pointing up at the card: turn / coin / known card, with a short note.</summary>
    static FrameworkElement Marker(HandMarker m)
    {
        var accent = m.Accent is SolidColorBrush sb ? sb.Color : Colors.White;
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(new TextBlock
        {
            Text = m.Top, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = m.Accent,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        if (m.Bottom.Length > 0)
            stack.Children.Add(new TextBlock
            {
                Text = m.Bottom, FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(0xD5, 0xDA, 0xE6)),
                HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 74, TextTrimming = TextTrimming.CharacterEllipsis,
            });
        var capsule = new Border
        {
            Background = new LinearGradientBrush(Color.FromArgb(0xF2, 0x23, 0x27, 0x38), Color.FromArgb(0xF2, 0x10, 0x12, 0x1B), 90),
            BorderBrush = new LinearGradientBrush(Color.FromArgb(0xFF, accent.R, accent.G, accent.B), Color.FromArgb(0x66, accent.R, accent.G, accent.B), 90),
            BorderThickness = new Thickness(1.4), CornerRadius = new CornerRadius(9),
            Padding = new Thickness(8, 2, 8, 3), MinWidth = 40, Child = stack,
        };
        // Notch: a small triangle in the accent colour on top of the capsule.
        var notch = new System.Windows.Shapes.Polygon
        {
            Points = new PointCollection { new(0, 6), new(5, 0), new(10, 6) },
            Fill = m.Accent, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, -1),
        };
        var root = new StackPanel
        {
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 1.5, Opacity = 0.75 },
        };
        root.Children.Add(notch);
        root.Children.Add(capsule);
        return root;
    }

    /// <summary>Places the overlay over the game's client area; hides it when the game isn't in front.</summary>
    void Follow()
    {
        if (!FollowGame) return;
        var hs = Win32.FindHearthstone();
        var fg = Win32.GetForegroundWindow();
        var self = new WindowInteropHelper(this).Handle;
        bool hasRect = Win32.ClientRect(hs, out var x, out var y, out var w, out var h);
        if (EditMode && !hasRect)
        {
            var area = SystemParameters.WorkArea;
            Left = area.Left; Top = area.Top; Width = area.Width; Height = area.Height;
            if (!IsVisible) Show();
            ApplyScale(Width, Height);
            return;
        }
        if (hs == IntPtr.Zero || (!EditMode && fg != hs && fg != self) || !hasRect)
        {
            if (IsVisible) Hide();
            return;
        }
        if (!IsVisible) Show();
        var dpi = Win32.GetDpiForWindow(hs);
        double k = dpi > 0 ? 96.0 / dpi : 1;
        Left = x * k; Top = y * k; Width = w * k; Height = h * k;
        ApplyScale(Width, Height);
    }

    public void ApplyScale(double width, double height)
    {
        // Design size 1920x1080; keep the panels proportional to the game's height (wide screens keep the sides).
        double s = height / 1080.0 * UserScale;
        Scale.ScaleX = Scale.ScaleY = s;
        Root.Width = width / s;
        Root.Height = height / s;
        LayoutMarkers();
    }
}

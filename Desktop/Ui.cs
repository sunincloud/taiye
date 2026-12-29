using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Styling;
using Avalonia.Controls.Presenters;
using SkiaSharp;
using Path = Avalonia.Controls.Shapes.Path;

namespace Taiye.Desktop;

// Unified layout, sizing and radius tokens for consistent visual rhythm across panes, popovers and settings.
internal static class Space
{
    public const double Xs = 4;
    public const double Sm = 8;
    public const double Md = 12;
    public const double Lg = 16;
    public const double Xl = 20;
    public const double Xxl = 24;

    public const double HeaderHeight = 68;
    public const double ControlHeight = 40;
    public const double IconButtonSize = 34;

    public const double RadiusSm = 10;
    public const double RadiusMd = 12;
    public const double RadiusLg = 16;
    public const double RadiusXl = 20;
}

internal static class Ui
{
    public static readonly IBrush Ink=Palette.Ink, Muted=Palette.Muted, Accent=Palette.Accent, Line=Palette.Line,
        Subtle=Palette.Subtle, Selected=Palette.Selected, Surface=Palette.Surface;
    public static TextBlock Label(string text, double size=14, IBrush? color=null, FontWeight? weight=null) => new()
    {
        Text=text, FontSize=size, Foreground=color??Ink, FontWeight=weight??FontWeight.Normal,
        VerticalAlignment=VerticalAlignment.Center, TextTrimming=TextTrimming.CharacterEllipsis
    };
    public static StackPanel Row(double spacing,params Control[] children)
    {
        var p = new StackPanel { Orientation=Orientation.Horizontal, Spacing=spacing, VerticalAlignment=VerticalAlignment.Center };
        foreach(var c in children) p.Children.Add(c);
        return p;
    }
    public static StackPanel Col(double spacing,params Control[] children)
    {
        var p = new StackPanel { Spacing=spacing };
        foreach(var c in children) p.Children.Add(c);
        return p;
    }
    public static T Center<T>(this T c) where T:Control { c.HorizontalAlignment=HorizontalAlignment.Center; return c; }
    public static Grid Cells(string columns,string rows,params (Control c,int x,int y)[] cells)
    {
        var g=new Grid {ColumnDefinitions=new ColumnDefinitions(columns),RowDefinitions=new RowDefinitions(rows)};
        foreach(var (c,x,y) in cells) { Grid.SetColumn(c,x); Grid.SetRow(c,y); g.Children.Add(c); }
        return g;
    }
    public static Border Card(Control? child, double radius, IBrush? color=null, string? shadow=null) => new()
    {
        Child=child,Background=color??Surface,CornerRadius=new(radius),
        BoxShadow=shadow==null?default:BoxShadows.Parse(shadow)
    };
    public static Button ButtonOf(Control body,Action click,string tip="",string? id=null)
    {
        var b=new Button { Content=body, Name=id, Padding=new(10,7), MinHeight=0, MinWidth=0,
            BorderThickness=new(0), Background=Brushes.Transparent, CornerRadius=new(9),
            HorizontalContentAlignment=HorizontalAlignment.Center,VerticalContentAlignment=VerticalAlignment.Center,
            Cursor=new(Avalonia.Input.StandardCursorType.Hand), VerticalAlignment=VerticalAlignment.Center };
        if(tip.Length>0) ToolTip.SetTip(b,tip);
        b.Classes.Add("action");
        b.Click+=(_,_)=>click();
        return b;
    }
    public static Button IconButton(string icon,string tip,Action action,string? id=null,double size=18,IBrush? color=null)
    {
        var b=ButtonOf(Icon(icon,size,color),action,tip,id);
        b.Width=b.Height=Space.IconButtonSize;
        b.Padding=new(0);
        return b;
    }
    public static void StyleButtons(Window w)
    {
        foreach(var (state,color) in new[]{(":pointerover",Palette.Hover),(":pressed",Palette.Pressed)})
        {
            var style=new Style(x=>x.OfType<Button>().Class("action").Class(state).Template().OfType<ContentPresenter>());
            style.Setters.Add(new Setter(ContentPresenter.BackgroundProperty,color));
            w.Styles.Add(style);
        }
    }
    public static Viewbox Icon(string key,double size=19, IBrush? color=null, double stroke=1.7)
    {
        var data=key switch
        {
            "search"=>"M17 10A7 7 0 1 1 3 10A7 7 0 1 1 17 10M15.5 15.5L21 21",
            "addchat"=>"M12 3Q22 3 22 12Q22 21 12 21Q9 21 7 20L3 21L4 17Q2 14 2 12Q2 3 12 3Z M8 12H16M12 8V16",
            "fold"=>"M4 3H20Q21 3 21 5V19Q21 21 19 21H5Q3 21 3 19V5Q3 3 4 3Z M9 3V21 M16 9L13 12L16 15",
            "sidebar-left"=>"M6.36 3.84H17.64A3.72 3.72 0 0 1 21.36 7.56V16.44A3.72 3.72 0 0 1 17.64 20.16H6.36A3.72 3.72 0 0 1 2.64 16.44V7.56A3.72 3.72 0 0 1 6.36 3.84Z M7.8 4.32V19.68",
            "sidebar-camera"=>"M6.36 3.84H17.64A3.72 3.72 0 0 1 21.36 7.56V16.44A3.72 3.72 0 0 1 17.64 20.16H6.36A3.72 3.72 0 0 1 2.64 16.44V7.56A3.72 3.72 0 0 1 6.36 3.84Z M12 15.2A3.2 3.2 0 1 0 12 8.8A3.2 3.2 0 1 0 12 15.2Z",
            "sidebar-right"=>"M6.36 3.84H17.64A3.72 3.72 0 0 1 21.36 7.56V16.44A3.72 3.72 0 0 1 17.64 20.16H6.36A3.72 3.72 0 0 1 2.64 16.44V7.56A3.72 3.72 0 0 1 6.36 3.84Z M16.2 4.32V19.68",
            "orbit"=>"M12 12m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0 M4 4C8 0 24 16 20 20C16 24 0 8 4 4Z M4 20C0 16 16 0 20 4C24 8 8 24 4 20Z",
            "clip"=>"M9 12L14 7A2.5 2.5 0 0 1 17.5 10.5L10 18A4 4 0 0 1 4.3 12.3L13 3.6A5.5 5.5 0 0 1 20.8 11.4L12 20.2",
            "menu"=>"M5 3.7H19Q21 3.7 21 6V18Q21 20.3 19 20.3H5Q3 20.3 3 18V6Q3 3.7 5 3.7Z M9 4V20 M5.7 8H6.4 M5.7 11H6.4",
            "new"=>"M13 4H6Q3.5 4 3.5 6.5V18Q3.5 20.5 6 20.5H17.5Q20 20.5 20 18V11 M10 14L10.7 10.5L18.5 2.7Q19.5 1.7 21.3 3.5Q22.3 4.5 21.3 5.5L13.5 13.3Z",
            "close"=>"M6 6L18 18M18 6L6 18", "min"=>"M5 12H19", "max"=>"M5 5H19V19H5Z",
            "win-min"=>"M7 12H17",
            "win-max"=>"M7.5 6.5H16.5Q17.5 6.5 17.5 7.5V16.5Q17.5 17.5 16.5 17.5H7.5Q6.5 17.5 6.5 16.5V7.5Q6.5 6.5 7.5 6.5Z",
            "win-restore"=>"M6.5 9H14Q15 9 15 10V17Q15 18 14 18H6.5Q5.5 18 5.5 17V10Q5.5 9 6.5 9Z M9 9V7.5Q9 6.5 10 6.5H17Q18 6.5 18 7.5V14.5Q18 15.5 17 15.5H15",
            "win-close"=>"M7 7L17 17M17 7L7 17",
            "right"=>"M9 5L16 12L9 19","back"=>"M15 5L8 12L15 19",
            "down"=>"M6 9L12 15L18 9", "up"=>"M12 20V4M5 11L12 4L19 11",
            "photo"=>"M6 3.5H18Q21 3.5 21 6.5V17.5Q21 20.5 18 20.5H6Q3 20.5 3 17.5V6.5Q3 3.5 6 3.5Z M3 16L8 11L14 17 M12 15L16 11L21 16 M15 8A1.2 1.2 0 1 0 17.4 8A1.2 1.2 0 1 0 15 8",
            "camera"=>"M3 6.5H7L9 3.5H15L17 6.5H20Q22 6.5 22 9V18Q22 20 20 20H4Q2 20 2 18V9Q2 6.5 3 6.5Z M8 13A4 4 0 1 0 16 13A4 4 0 1 0 8 13",
            "off"=>"M2 2L22 22 M6 6H4Q2 6 2 9V18Q2 20 4 20H17 M9 4L9.5 3.5H15L17 6.5H20Q22 6.5 22 9V17 M8.5 10Q6 17 14 16.5 M13 9Q16 9 16 12",
            "retry"=>"M20 10A8 8 0 1 0 19.5 15M20 4V10H14",
            "settings"=>"M10 2H14L14.8 4.7L17 5.8L19.6 5.2L21.7 8.7L19.7 11V13L21.7 15.3L19.6 18.8L17 18.2L14.8 19.3L14 22H10L9.2 19.3L7 18.2L4.4 18.8L2.3 15.3L4.3 13V11L2.3 8.7L4.4 5.2L7 5.8L9.2 4.7Z M9 12A3 3 0 1 0 15 12A3 3 0 1 0 9 12",
            "copy"=>"M8 8H20V21H8Z M4 16V4H15",
            "chat"=>"M12 3Q22 3 22 12Q22 21 12 21Q9 21 7 20L3 21L4 17Q2 14 2 12Q2 3 12 3Z",
            "steps"=>"M4 6H5M4 12H5M4 18H5M9 6H20M9 12H18M9 18H15",
            "hint"=>"M9 17Q9 15 7 13A7 7 0 1 1 17 13Q15 15 15 17Z M10 21H14",
            "answer"=>"M4 4H20V16H10L5 20V16H4Z M8 10L11 13L16 8",
            "edit"=>"M4 20L5 15L16 4Q17 3 18 4L20 6Q21 7 20 8L9 19Z M14 6L18 10",
            "trash"=>"M3 6H21 M9 6V3H15V6 M5 6L6 20Q6 21 8 21H16Q18 21 18 20L19 6 M10 10V17 M14 10V17",
            "more"=>"M4 12H5 M11.5 12H12.5 M19 12H20",
            "palette"=>"M12 2A10 10 0 0 0 12 22Q16 22 14 18Q13 15 17 15H19Q22 15 22 12A10 10 0 0 0 12 2Z M7 11H7.5 M10 7H10.5 M15 7H15.5 M18 11H18.5",
            "pin"=>"M8 3H16L15 10L19 14H5L9 10Z M12 14V22",
            "check"=>"M4 12L10 18L20 6",
            "expand"=>"M4 9V4H9M15 4H20V9M20 15V20H15M9 20H4V15",
            "collapse"=>"M4 9H9V4M15 4V9H20M20 15H15V20M9 20V15H4",
            "math"=>"M3 12H6L10 20L15 4H22 M15 14L21 20 M21 14L15 20",
            "users"=>"M16 20V18A4 4 0 0 0 12 14H6A4 4 0 0 0 2 18V20 M9 10A3.5 3.5 0 1 0 9 3A3.5 3.5 0 1 0 9 10 M22 20V18A3.5 3.5 0 0 0 19 14.6 M16 3.3A3.5 3.5 0 0 1 16 9.8",
            "spark"=>"M12 3L14.2 9.2L20.5 11.5L14.2 13.8L12 20L9.8 13.8L3.5 11.5L9.8 9.2Z",
            "mic"=>"M12 3A3 3 0 0 0 9 6V11A3 3 0 0 0 15 11V6A3 3 0 0 0 12 3Z M19 10V11A7 7 0 0 1 5 11V10 M12 18V21 M8.5 21H15.5",
            "volume"=>"M4 9.5H8L13 5V19L8 14.5H4Z M16.5 8.5A4.5 4.5 0 0 1 16.5 15.5 M19 6A8 8 0 0 1 19 18",
            "stop"=>"M7 7H17V17H7Z",
            "globe"=>"M12 2.5A9.5 9.5 0 1 0 12 21.5A9.5 9.5 0 1 0 12 2.5Z M2.8 12H21.2 M12 2.5C9.2 5.4 8 8.6 8 12C8 15.4 9.2 18.6 12 21.5 M12 2.5C14.8 5.4 16 8.6 16 12C16 15.4 14.8 18.6 12 21.5",
            "external"=>"M14 4H20V10 M10 14L20 4 M19 14V18.5Q19 20 17.5 20H5.5Q4 20 4 18.5V6.5Q4 5 5.5 5H10",
            "plus"=>"M12 5V19M5 12H19",
            "book"=>"M4 5.5Q4 4 6 4H11Q12 4 12 5.5V19.5Q12 18.5 10.5 18.5H6Q4 18.5 4 17Z M20 5.5Q20 4 18 4H13Q12 4 12 5.5V19.5Q12 18.5 13.5 18.5H18Q20 18.5 20 17Z",
            "crop"=>"M6 3V17Q6 18 7 18H21 M3 6H17Q18 6 18 7V21",
            "doc"=>"M6 3H14L19 8V19Q19 21 17 21H7Q5 21 5 19V5Q5 3 6 3Z M14 3V8H19 M9 13H15 M9 16.5H13.5",
            "plug"=>"M9 3V8 M15 3V8 M7 8H17V11A5 5 0 0 1 7 11Z M12 16V21",
            "quote"=>"M4 11H10V17H5V13Q5 8 9 6 M14 11H20V17H15V13Q15 8 19 6",
            "download"=>"M12 4V15 M7.5 10.5L12 15L16.5 10.5 M5 19H19",
            "research"=>"M10.5 17A6.5 6.5 0 1 1 10.5 4A6.5 6.5 0 1 1 10.5 17Z M15.5 15.5L20.5 20.5 M10.5 7.5V13.5 M7.5 10.5H13.5",
            _=>throw new ArgumentException(key)
        };
        var path=new Path {Data=Geometry.Parse(data),Stroke=color??Ink,StrokeThickness=key=="more"?2.8:stroke,
            StrokeJoin=PenLineJoin.Round,StrokeLineCap=PenLineCap.Round};
        return new Viewbox {Width=size,Height=size,Child=new Canvas {Width=24,Height=24,Children={path}}};
    }
}

// G2-continuous rounded rectangle container (Apple/Figma ~60% corner smoothing) with exact curvature continuity
// (kappa: 0 at straight edges -> 1/r across the 36-deg central arc -> 0) and matching soft contour shadow.
internal sealed class ContinuousCard : Decorator
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<ContinuousCard, IBrush?>(nameof(Background));
    public static readonly StyledProperty<IBrush?> BorderBrushProperty =
        AvaloniaProperty.Register<ContinuousCard, IBrush?>(nameof(BorderBrush));
    public static readonly StyledProperty<double> BorderThicknessProperty =
        AvaloniaProperty.Register<ContinuousCard, double>(nameof(BorderThickness), 1.0);
    public static readonly StyledProperty<double> CornerRadiusProperty =
        AvaloniaProperty.Register<ContinuousCard, double>(nameof(CornerRadius), 20.0);
    public static readonly StyledProperty<bool> ElevationProperty =
        AvaloniaProperty.Register<ContinuousCard, bool>(nameof(Elevation), true);

    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public IBrush? BorderBrush { get => GetValue(BorderBrushProperty); set => SetValue(BorderBrushProperty, value); }
    public double BorderThickness { get => GetValue(BorderThicknessProperty); set => SetValue(BorderThicknessProperty, value); }
    public double CornerRadius { get => GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public bool Elevation { get => GetValue(ElevationProperty); set => SetValue(ElevationProperty, value); }

    // Exact G2 continuous corner coefficients for Figma/iOS 60% corner smoothing (36-deg circular arc + 27-deg G2 cubic transitions).
    private const double KExtend = 1.28;
    private const double KCtrl1 = 0.95036;
    private const double KCtrl2 = 0.75992;
    private const double KArcNear = 0.10899;
    private const double KArcFar = 0.54601;

    static ContinuousCard()
    {
        AffectsRender<ContinuousCard>(BackgroundProperty, BorderBrushProperty, BorderThicknessProperty, CornerRadiusProperty, ElevationProperty);
    }

    private void OnBrushChanged(object? sender, AvaloniaPropertyChangedEventArgs e) => InvalidateVisual();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BackgroundProperty || change.Property == BorderBrushProperty)
        {
            if (change.OldValue is SolidColorBrush oldBrush) oldBrush.PropertyChanged -= OnBrushChanged;
            if (change.NewValue is SolidColorBrush newBrush) newBrush.PropertyChanged += OnBrushChanged;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (Background is SolidColorBrush bg) bg.PropertyChanged += OnBrushChanged;
        if (BorderBrush is SolidColorBrush bd) bd.PropertyChanged += OnBrushChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (Background is SolidColorBrush bg) bg.PropertyChanged -= OnBrushChanged;
        if (BorderBrush is SolidColorBrush bd) bd.PropertyChanged -= OnBrushChanged;
        base.OnDetachedFromVisualTree(e);
    }

    public static StreamGeometry BuildGeometry(double width, double height, double radius, double inset = 0)
    {
        var g = new StreamGeometry();
        double x0 = inset, y0 = inset;
        double w = Math.Max(0, width - inset * 2);
        double h = Math.Max(0, height - inset * 2);
        if (w <= 0 || h <= 0) return g;
        double x1 = x0 + w, y1 = y0 + h;
        double r = Math.Clamp(radius - inset, 0, Math.Min(w, h) / (2.0 * KExtend));
        double d = r * KExtend, c1 = r * KCtrl1, c2 = r * KCtrl2, an = r * KArcNear, af = r * KArcFar;
        var arcSize = new Size(r, r);

        using var ctx = g.Open();
        // Start on top edge after top-left continuous transition, trace clockwise.
        ctx.BeginFigure(new Point(x0 + d, y0), true);
        // Top edge -> Top-Right corner
        ctx.LineTo(new Point(x1 - d, y0));
        ctx.CubicBezierTo(new Point(x1 - c1, y0), new Point(x1 - c2, y0), new Point(x1 - af, y0 + an));
        ctx.ArcTo(new Point(x1 - an, y0 + af), arcSize, 0, false, SweepDirection.Clockwise);
        ctx.CubicBezierTo(new Point(x1, y0 + c2), new Point(x1, y0 + c1), new Point(x1, y0 + d));
        // Right edge -> Bottom-Right corner
        ctx.LineTo(new Point(x1, y1 - d));
        ctx.CubicBezierTo(new Point(x1, y1 - c1), new Point(x1, y1 - c2), new Point(x1 - an, y1 - af));
        ctx.ArcTo(new Point(x1 - af, y1 - an), arcSize, 0, false, SweepDirection.Clockwise);
        ctx.CubicBezierTo(new Point(x1 - c2, y1), new Point(x1 - c1, y1), new Point(x1 - d, y1));
        // Bottom edge -> Bottom-Left corner
        ctx.LineTo(new Point(x0 + d, y1));
        ctx.CubicBezierTo(new Point(x0 + c1, y1), new Point(x0 + c2, y1), new Point(x0 + af, y1 - an));
        ctx.ArcTo(new Point(x0 + an, y1 - af), arcSize, 0, false, SweepDirection.Clockwise);
        ctx.CubicBezierTo(new Point(x0, y1 - c2), new Point(x0, y1 - c1), new Point(x0, y1 - d));
        // Left edge -> Top-Left corner
        ctx.LineTo(new Point(x0, y0 + d));
        ctx.CubicBezierTo(new Point(x0, y0 + c1), new Point(x0, y0 + c2), new Point(x0 + an, y0 + af));
        ctx.ArcTo(new Point(x0 + af, y0 + an), arcSize, 0, false, SweepDirection.Clockwise);
        ctx.CubicBezierTo(new Point(x0 + c2, y0), new Point(x0 + c1, y0), new Point(x0 + d, y0));
        ctx.EndFigure(true);
        return g;
    }

    private static SKPath BuildSkPath(float width, float height, float radius)
    {
        var path = new SKPath();
        float r = Math.Clamp(radius, 0f, Math.Min(width, height) / (2f * (float)KExtend));
        float d = r * (float)KExtend, c1 = r * (float)KCtrl1, c2 = r * (float)KCtrl2, an = r * (float)KArcNear, af = r * (float)KArcFar;
        path.MoveTo(d, 0);
        path.LineTo(width - d, 0);
        path.CubicTo(width - c1, 0, width - c2, 0, width - af, an);
        path.ArcTo(r, r, 0, SKPathArcSize.Small, SKPathDirection.Clockwise, width - an, af);
        path.CubicTo(width, c2, width, c1, width, d);
        path.LineTo(width, height - d);
        path.CubicTo(width, height - c1, width, height - c2, width - an, height - af);
        path.ArcTo(r, r, 0, SKPathArcSize.Small, SKPathDirection.Clockwise, width - af, height - an);
        path.CubicTo(width - c2, height, width - c1, height, width - d, height);
        path.LineTo(d, height);
        path.CubicTo(c1, height, c2, height, af, height - an);
        path.ArcTo(r, r, 0, SKPathArcSize.Small, SKPathDirection.Clockwise, an, height - af);
        path.CubicTo(0, height - c2, 0, height - c1, 0, height - d);
        path.LineTo(0, d);
        path.CubicTo(0, c1, 0, c2, an, af);
        path.ArcTo(r, r, 0, SKPathArcSize.Small, SKPathDirection.Clockwise, af, an);
        path.CubicTo(c2, 0, c1, 0, d, 0);
        path.Close();
        return path;
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        if (Elevation)
            context.Custom(new ShadowDrawOp(new Rect(-28, -16, w + 56, h + 56), (float)w, (float)h, (float)CornerRadius));

        var fillGeom = BuildGeometry(w, h, CornerRadius, inset: 0);
        if (Background != null)
            context.DrawGeometry(Background, null, fillGeom);

        if (BorderBrush != null && BorderThickness > 0)
        {
            var strokeGeom = BuildGeometry(w, h, CornerRadius, inset: BorderThickness / 2.0);
            context.DrawGeometry(null, new Pen(BorderBrush, BorderThickness), strokeGeom);
        }
    }

    private sealed class ShadowDrawOp(Rect bounds, float width, float height, float radius) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public void Dispose() { }
        public bool Equals(ICustomDrawOperation? other) => false;
        public bool HitTest(Point p) => false;

        public void Render(ImmediateDrawingContext context)
        {
            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature == null) return;
            using var lease = leaseFeature.Lease();
            var canvas = lease.SkCanvas;
            using var path = BuildSkPath(width, height, radius);
            canvas.Save();
            // Soft dual-layer squircle shadow matching the original composer elevation.
            using (var p1 = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, 18), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 11f) })
            {
                canvas.Save();
                canvas.Translate(0, 7f);
                canvas.DrawPath(path, p1);
                canvas.Restore();
            }
            using (var p2 = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, 10), MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 2.5f) })
            {
                canvas.Save();
                canvas.Translate(0, 2f);
                canvas.DrawPath(path, p2);
                canvas.Restore();
            }
            canvas.Restore();
        }
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Svg.Skia;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

// Renders AI-generated SVG diagrams as crisp native Skia vector graphics via Svg.Skia (MIT).
internal sealed class SvgCanvas : Control
{
    private readonly SKPicture picture;
    private readonly SKRect cull;

    internal SvgCanvas(SKPicture picture)
    {
        this.picture = picture;
        cull = picture.CullRect;
        double aspect = cull.Width > 0 && cull.Height > 0 ? cull.Width / cull.Height : 16d / 9d;
        double w = Math.Clamp(cull.Width > 0 ? cull.Width : 420, 220, 620);
        double h = Math.Clamp(w / aspect, 140, 380);
        Width = w;
        Height = h;
    }

    public override void Render(DrawingContext context) =>
        context.Custom(new DrawOp(new Rect(Bounds.Size), picture, cull));

    private sealed class DrawOp(Rect bounds, SKPicture picture, SKRect cull) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public void Dispose() { }
        public bool Equals(ICustomDrawOperation? other) => false;
        public bool HitTest(Point p) => bounds.Contains(p);

        public void Render(ImmediateDrawingContext context)
        {
            var feature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (feature == null || cull.Width <= 0 || cull.Height <= 0) return;
            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;
            canvas.Save();
            float scale = Math.Min((float)bounds.Width / cull.Width, (float)bounds.Height / cull.Height);
            float dx = ((float)bounds.Width - cull.Width * scale) / 2f - cull.Left * scale;
            float dy = ((float)bounds.Height - cull.Height * scale) / 2f - cull.Top * scale;
            canvas.Translate(dx, dy);
            canvas.Scale(scale);
            canvas.DrawPicture(picture);
            canvas.Restore();
        }
    }
}

internal static class SvgWidget
{
    internal static Control? TryCreate(string svgMarkup, Action<string>? onCopy = null, Action<Control>? onZoom = null)
    {
        if (string.IsNullOrWhiteSpace(svgMarkup) || !svgMarkup.Contains("<svg", StringComparison.OrdinalIgnoreCase))
            return null;
        try
        {
            var svg = new SKSvg();
            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(svgMarkup));
            var picture = svg.Load(stream);
            if (picture == null || picture.CullRect.Width <= 0 || picture.CullRect.Height <= 0)
                return null;

            var canvas = new SvgCanvas(picture).Center();
            // SVG diagrams from LLMs frequently use dark strokes, so give them a clean bright drawing board with subtle border.
            var board = Card(canvas, Space.RadiusMd, Brushes.White);
            board.Padding = new(Space.Md);
            board.BorderBrush = Line;
            board.BorderThickness = new(1);

            var title = Row(6, Icon("spark", 14, Accent), Label("矢量示意图", 13, Ink, FontWeight.SemiBold));
            var actions = Row(Space.Xs);
            if (onZoom != null)
            {
                var zoom = IconButton("expand", "放大查看", () =>
                {
                    var big = new SvgCanvas(picture) { Width = 780, Height = 520 };
                    var frame = Card(big, Space.RadiusLg, Brushes.White);
                    frame.Padding = new(Space.Xl);
                    onZoom(frame);
                }, size: 15, color: Muted);
                zoom.Width = zoom.Height = 30;
                actions.Children.Add(zoom);
            }
            if (onCopy != null)
            {
                var copy = IconButton("copy", "复制 SVG 代码", () => onCopy(svgMarkup), size: 15, color: Muted);
                copy.Width = copy.Height = 30;
                actions.Children.Add(copy);
            }
            var header = Cells("*,Auto", "Auto", (title, 0, 0), (actions, 1, 0));
            var card = Card(Col(Space.Sm, header, board), Space.RadiusLg, Subtle);
            card.Name = "SvgWidget";
            card.Padding = new(Space.Md);
            card.BorderBrush = Line;
            card.BorderThickness = new(1);
            return card;
        }
        catch { return null; }
    }
}

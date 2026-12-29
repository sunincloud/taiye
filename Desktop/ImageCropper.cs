using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SkiaSharp;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

// Interactive rectangular crop control for isolating a single problem from a full-page photo or screenshot.
internal sealed class ImageCropView : Control
{
    private readonly Bitmap bitmap;
    private readonly int imgW, imgH;
    private Rect imageRect;
    private Rect normCrop = new(0.08, 0.08, 0.84, 0.84);
    private bool dragging;
    private Point dragStart;
    public event Action<Rect>? SelectionChanged;

    public Rect NormalizedCrop => normCrop;

    public ImageCropView(Bitmap bmp)
    {
        bitmap = bmp;
        imgW = Math.Max(1, bmp.PixelSize.Width);
        imgH = Math.Max(1, bmp.PixelSize.Height);
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    public void Reset()
    {
        normCrop = new Rect(0, 0, 1, 1);
        InvalidateVisual();
        SelectionChanged?.Invoke(normCrop);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || imageRect.Width <= 0 || imageRect.Height <= 0) return;
        var p = ClampToImage(e.GetPosition(this));
        dragging = true;
        dragStart = p;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!dragging || imageRect.Width <= 0 || imageRect.Height <= 0) return;
        var cur = ClampToImage(e.GetPosition(this));
        double x0 = Math.Min(dragStart.X, cur.X);
        double y0 = Math.Min(dragStart.Y, cur.Y);
        double w = Math.Max(12, Math.Abs(cur.X - dragStart.X));
        double h = Math.Max(12, Math.Abs(cur.Y - dragStart.Y));
        double nx = Math.Clamp((x0 - imageRect.X) / imageRect.Width, 0, 0.96);
        double ny = Math.Clamp((y0 - imageRect.Y) / imageRect.Height, 0, 0.96);
        double nw = Math.Clamp(w / imageRect.Width, 0.04, 1 - nx);
        double nh = Math.Clamp(h / imageRect.Height, 0.04, 1 - ny);
        normCrop = new Rect(nx, ny, nw, nh);
        InvalidateVisual();
        SelectionChanged?.Invoke(normCrop);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!dragging) return;
        dragging = false;
        e.Pointer.Capture(null);
    }

    private Point ClampToImage(Point p) => new(
        Math.Clamp(p.X, imageRect.Left, imageRect.Right),
        Math.Clamp(p.Y, imageRect.Top, imageRect.Bottom));

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
        double scale = Math.Min(Bounds.Width / imgW, Bounds.Height / imgH);
        double drawW = imgW * scale, drawH = imgH * scale;
        imageRect = new Rect((Bounds.Width - drawW) / 2, (Bounds.Height - drawH) / 2, drawW, drawH);

        context.DrawImage(bitmap, new Rect(0, 0, imgW, imgH), imageRect);

        var cropRect = new Rect(
            imageRect.X + normCrop.X * imageRect.Width,
            imageRect.Y + normCrop.Y * imageRect.Height,
            normCrop.Width * imageRect.Width,
            normCrop.Height * imageRect.Height);

        var scrim = new SolidColorBrush(Color.FromArgb(135, 0, 0, 0));
        // Dim the 4 bands outside the crop selection
        context.FillRectangle(scrim, new Rect(imageRect.Left, imageRect.Top, imageRect.Width, Math.Max(0, cropRect.Top - imageRect.Top)));
        context.FillRectangle(scrim, new Rect(imageRect.Left, cropRect.Bottom, imageRect.Width, Math.Max(0, imageRect.Bottom - cropRect.Bottom)));
        context.FillRectangle(scrim, new Rect(imageRect.Left, cropRect.Top, Math.Max(0, cropRect.Left - imageRect.Left), cropRect.Height));
        context.FillRectangle(scrim, new Rect(cropRect.Right, cropRect.Top, Math.Max(0, imageRect.Right - cropRect.Right), cropRect.Height));

        // Crisp accent selection frame + rule-of-thirds guides
        context.DrawRectangle(null, new Pen(Palette.Accent, 2), cropRect);
        var guidePen = new Pen(new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), 1);
        for (int i = 1; i <= 2; i++)
        {
            double gx = cropRect.Left + cropRect.Width * i / 3.0;
            double gy = cropRect.Top + cropRect.Height * i / 3.0;
            context.DrawLine(guidePen, new Point(gx, cropRect.Top), new Point(gx, cropRect.Bottom));
            context.DrawLine(guidePen, new Point(cropRect.Left, gy), new Point(cropRect.Right, gy));
        }
    }

    public static string CropDataUrl(string dataUrl, Rect norm)
    {
        var bytes = Convert.FromBase64String(dataUrl[(dataUrl.IndexOf(',') + 1)..]);
        using var src = SKBitmap.Decode(bytes) ?? throw new InvalidDataException();
        int x = Math.Clamp((int)Math.Round(norm.X * src.Width), 0, Math.Max(0, src.Width - 1));
        int y = Math.Clamp((int)Math.Round(norm.Y * src.Height), 0, Math.Max(0, src.Height - 1));
        int w = Math.Clamp((int)Math.Round(norm.Width * src.Width), 16, src.Width - x);
        int h = Math.Clamp((int)Math.Round(norm.Height * src.Height), 16, src.Height - y);
        using var cropped = new SKBitmap(w, h);
        if (!src.ExtractSubset(cropped, new SKRectI(x, y, x + w, y + h)))
            return dataUrl;
        using var encoded = cropped.Encode(SKEncodedImageFormat.Jpeg, 92);
        return "data:image/jpeg;base64," + Convert.ToBase64String(encoded.ToArray());
    }
}

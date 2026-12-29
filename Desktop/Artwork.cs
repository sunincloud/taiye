using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Taiye.Desktop;

internal sealed class Viewfinder : Control
{
    private void OnThemeChanged(object? sender, AvaloniaPropertyChangedEventArgs e) => InvalidateVisual();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Palette.CameraFrame.PropertyChanged += OnThemeChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Palette.CameraFrame.PropertyChanged -= OnThemeChanged;
        base.OnDetachedFromVisualTree(e);
    }

    public override void Render(DrawingContext c)
    {
        var w=Bounds.Width;var h=Bounds.Height;var dot=Palette.CameraGrid;
        for(double x=w/2%20;x<w;x+=20)
            for(double y=h/2%20;y<h;y+=20) c.DrawEllipse(dot,null,new(x,y),.8,.8);
        var p=new Pen(Palette.CameraFrame,2,lineCap:PenLineCap.Round);
        var dx=Math.Min(w*.36,h*.38);var dy=dx*.78;
        foreach(int x in new[]{-1,1}) foreach(int y in new[]{-1,1})
        {
            double a=w/2+x*dx,b=h/2+y*dy;
            var g=new StreamGeometry();using(var ctx=g.Open())
            {
                ctx.BeginFigure(new(a-21*x,b),false);ctx.LineTo(new(a-9*x,b));
                ctx.QuadraticBezierTo(new(a,b),new(a,b-9*y));ctx.LineTo(new(a,b-21*y));ctx.EndFigure(false);
            }
            c.DrawGeometry(null,p,g);
        }
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Taiye.Storage;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

internal sealed class Viewfinder : Control
{
    public override void Render(DrawingContext c)
    {
        var w=Bounds.Width;var h=Bounds.Height;var dot=Brush("#19607493");
        for(double x=w/2%20;x<w;x+=20)
            for(double y=h/2%20;y<h;y+=20) c.DrawEllipse(dot,null,new(x,y),.8,.8);
        var p=new Pen(Brush("#92A1B8"),2,lineCap:PenLineCap.Round);
        var dx=Math.Min(w*.36,h*.47);var dy=dx*.73;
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

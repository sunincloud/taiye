using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Controls.Presenters;
using Path = Avalonia.Controls.Shapes.Path;

namespace Taiye.Desktop;

internal static class Ui
{
    public static IBrush Brush(string hex) => new SolidColorBrush(Color.Parse(hex));
    public static readonly IBrush Ink=Brush("#202126"), Muted=Brush("#727680"), Blue=Brush("#136DE4"), Line=Brush("#E4E5E9");
    public static readonly IBrush Light=Brush("#F3F4F6"), White=Brushes.White;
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
        Child=child,Background=color??White,CornerRadius=new(radius),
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
    public static Button IconButton(string icon,string tip,Action action,string? id=null)
    {
        var b=ButtonOf(Icon(icon),action,tip,id); b.Padding=new(7);return b;
    }
    public static void StyleButtons(Window w)
    {
        foreach(var (state,color) in new[]{(":pointerover","#13000000"),(":pressed","#21000000")})
        {
            var style=new Style(x=>x.OfType<Button>().Class("action").Class(state).Template().OfType<ContentPresenter>());
            style.Setters.Add(new Setter(ContentPresenter.BackgroundProperty,Brush(color)));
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
            "orbit"=>"M12 12m-1 0a1 1 0 1 0 2 0a1 1 0 1 0 -2 0 M4 4C8 0 24 16 20 20C16 24 0 8 4 4Z M4 20C0 16 16 0 20 4C24 8 8 24 4 20Z",
            "clip"=>"M9 12L14 7A2.5 2.5 0 0 1 17.5 10.5L10 18A4 4 0 0 1 4.3 12.3L13 3.6A5.5 5.5 0 0 1 20.8 11.4L12 20.2",
            "menu"=>"M5 3.7H19Q21 3.7 21 6V18Q21 20.3 19 20.3H5Q3 20.3 3 18V6Q3 3.7 5 3.7Z M9 4V20 M5.7 8H6.4 M5.7 11H6.4",
            "new"=>"M13 4H6Q3.5 4 3.5 6.5V18Q3.5 20.5 6 20.5H17.5Q20 20.5 20 18V11 M10 14L10.7 10.5L18.5 2.7Q19.5 1.7 21.3 3.5Q22.3 4.5 21.3 5.5L13.5 13.3Z",
            "close"=>"M6 6L18 18M18 6L6 18", "min"=>"M5 12H19", "max"=>"M5 5H19V19H5Z",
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
            "quick"=>"M14 2L4 14H11L10 22L20 9H13Z",
            "pin"=>"M8 3H16L15 10L19 14H5L9 10Z M12 14V22",
            "check"=>"M4 12L10 18L20 6",
            "expand"=>"M4 9V4H9M15 4H20V9M20 15V20H15M9 20H4V15",
            "collapse"=>"M4 9H9V4M15 4V9H20M20 15H15V20M9 20V15H4",
            "math"=>"M3 12H6L10 20L15 4H22 M15 14L21 20 M21 14L15 20",
            _=>throw new ArgumentException(key)
        };
        var path=new Path {Data=Geometry.Parse(data),Stroke=color??Ink,StrokeThickness=stroke,
            StrokeJoin=PenLineJoin.Round,StrokeLineCap=PenLineCap.Round};
        return new Viewbox {Width=size,Height=size,Child=new Canvas {Width=24,Height=24,Children={path}}};
    }
}

using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace Taiye.Desktop;

internal readonly record struct Appearance(bool Dark, Color Accent)
{
    public static readonly Appearance Default = new(false, Color.Parse("#08796B"));
}

// Shared mutable brushes keep controls, popovers, camera chrome and templates in sync during live theme preview.
internal static class Palette
{
    public static Appearance Current { get; private set; } = Appearance.Default;
    public static readonly SolidColorBrush Ink=new(), Muted=new(), Accent=new(), Action=new(), OnAction=new(),
        Surface=new(), Canvas=new(), Sidebar=new(), Subtle=new(), Selected=new(), Line=new(), Focus=new(),
        Hover=new(), Pressed=new(), ActionHover=new(), ActionPressed=new(), Disabled=new(),
        Danger=new(), DangerFill=new(), DangerAction=new(), Warning=new(), Scrim=new(), Toast=new(), ToastText=new(),
        Track=new(), TrackStart=new(), TrackEnd=new(), Intense=new(), IntenseStart=new(), IntenseEnd=new(),
        Thumb=new(), ThumbBorder=new();
    public static readonly SolidColorBrush CameraInk=Brush("#FFFFFF"), CameraBackdrop=new(),
        CameraButton=Brush("#35FFFFFF"), CameraLens=Brush("#1FFFFFFF"), CameraRing=new(),
        CameraStandby=Brush("#9CA3AF"), CameraActive=new(), CameraOutline=new(),
        CameraGrid=Brush("#14FFFFFF"), CameraFrame=new(), ThumbnailAction=new();
    public static readonly LinearGradientBrush CameraGradient = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = { new GradientStop { Offset = 0 }, new GradientStop { Offset = 1 } }
    };

    static Palette() => Apply(Appearance.Default);
    private static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));

    public static Color Mix(Color a, Color b, double fraction)
    {
        byte Channel(byte x, byte y) => (byte)Math.Round(x + (y - x) * fraction);
        return Color.FromRgb(Channel(a.R,b.R),Channel(a.G,b.G),Channel(a.B,b.B));
    }

    private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

    private static double Luminance(Color color)
    {
        static double Linear(byte channel)
        {
            double c=channel/255d;
            return c<=0.04045 ? c/12.92 : Math.Pow((c+0.055)/1.055,2.4);
        }
        return .2126*Linear(color.R)+.7152*Linear(color.G)+.0722*Linear(color.B);
    }

    internal static double Contrast(Color a, Color b)
    {
        double x=Luminance(a)+.05, y=Luminance(b)+.05;
        return Math.Max(x,y)/Math.Min(x,y);
    }

    private static Color Accessible(Color source, Color background, double ratio)
    {
        if(Contrast(source,background)>=ratio) return source;
        var target=Luminance(background)>.4 ? Colors.Black : Colors.White;
        double low=0,high=1;
        for(int i=0;i<10;i++)
        {
            double mid=(low+high)/2;
            if(Contrast(Mix(source,target,mid),background)>=ratio) high=mid;
            else low=mid;
        }
        return Mix(source,target,high);
    }

    public static void Apply(Appearance appearance)
    {
        Current=appearance;
        bool dark=appearance.Dark;
        var seed=appearance.Accent;
        Color Pair(string light,string night) => Color.Parse(dark?night:light);
        // Pure neutral bases lightly harmonized with the active accent seed so no stale green hue leaks into other themes.
        Color Neutral(string light,string night,double tint) => Mix(Pair(light,night),seed,tint);

        Surface.Color=Pair("#FFFFFF","#181B20");
        Canvas.Color=Neutral("#F8F9FB","#13161B",dark ? .02 : .015);
        Sidebar.Color=Neutral("#F3F4F6","#15181E",dark ? .03 : .025);
        Subtle.Color=Neutral("#F1F3F5","#242931",dark ? .04 : .025);
        Ink.Color=Pair("#181C22","#EDF0F4");
        Muted.Color=Pair("#5E6672","#9EA7B3");
        Line.Color=Neutral("#DFE3E8","#343B44",dark ? .04 : .03);
        Selected.Color=Mix(Surface.Color,seed,dark ? .22 : .11);
        Accent.Color=Accessible(seed,Selected.Color,4.6);
        OnAction.Color=Colors.White;
        Action.Color=Accessible(seed,OnAction.Color,4.6);
        ActionHover.Color=Mix(Action.Color,Colors.Black,.09);
        ActionPressed.Color=Mix(Action.Color,Colors.Black,.17);
        Focus.Color=Accessible(seed,Surface.Color,3.1);
        Hover.Color=Mix(Surface.Color,Accent.Color,dark ? .14 : .07);
        Pressed.Color=Mix(Surface.Color,Accent.Color,dark ? .22 : .14);
        Disabled.Color=Neutral("#D4D8DF","#434A54",dark ? .05 : .04);
        Danger.Color=Pair("#B52835","#FF8C95");
        DangerFill.Color=Pair("#FFF0F1","#3C252A");
        DangerAction.Color=Pair("#BB2A38","#B52D3F");
        Warning.Color=Pair("#8A5900","#F4C66B");
        Scrim.Color=dark ? Color.Parse("#8806080C") : Color.Parse("#591B2028");
        Toast.Color=Ink.Color;
        ToastText.Color=Surface.Color;

        Track.Color=Neutral("#E6E9EE","#333A44",dark ? .04 : .03);
        TrackStart.Color=Accessible(seed,Surface.Color,3.4);
        // Derive TrackEnd from the active seed rather than a fixed teal color.
        var trackLighter=Mix(TrackStart.Color,dark ? Colors.White : Mix(seed,Colors.White,.45),.34);
        TrackEnd.Color=Accessible(trackLighter,Colors.White,3);
        var violet=Mix(seed,Pair("#6743AA","#AF88FF"),.83);
        Intense.Color=Accessible(violet,Surface.Color,4.7);
        IntenseStart.Color=Accessible(Mix(violet,Color.Parse("#52368B"),.55),Colors.White,4.5);
        IntenseEnd.Color=Accessible(Mix(violet,Color.Parse("#29134F"),.8),Colors.White,4.5);
        Thumb.Color=Colors.White;
        ThumbBorder.Color=Neutral("#CFD5DD","#7D8694",dark ? .05 : .04);

        // Camera chrome harmonizes subtly with the chosen accent instead of staying permanently teal-green.
        var camTop=Mix(Color.Parse("#2B303A"),seed,.14);
        var camBottom=Mix(Color.Parse("#171A21"),seed,.10);
        CameraGradient.GradientStops[0].Color=camTop;
        CameraGradient.GradientStops[1].Color=camBottom;
        CameraBackdrop.Color=WithAlpha(Mix(Color.Parse("#14171D"),seed,.10),0xA8);
        CameraRing.Color=WithAlpha(Mix(Color.Parse("#0E1015"),seed,.08),0x55);
        CameraActive.Color=Mix(Action.Color,Colors.White,.38);
        CameraOutline.Color=Mix(Color.Parse("#A4ACB8"),seed,.15);
        CameraFrame.Color=WithAlpha(Mix(Color.Parse("#EEF2F7"),seed,.22),0x72);
        ThumbnailAction.Color=WithAlpha(Mix(Color.Parse("#1E232C"),seed,.10),0xE6);

        if(Application.Current is not { } app) return;
        app.RequestedThemeVariant=dark?ThemeVariant.Dark:ThemeVariant.Light;
        app.Resources["SystemAccentColor"]=Action.Color;
        app.Resources["SystemAccentColorDark1"]=ActionHover.Color;
        app.Resources["SystemAccentColorDark2"]=ActionPressed.Color;
        app.Resources["SystemAccentColorLight1"]=Mix(Action.Color,Colors.White,.18);
        app.Resources["SystemAccentColorLight2"]=Mix(Action.Color,Colors.White,.35);
        app.Resources["ToggleSwitchFillOn"]=Action;
        app.Resources["ToggleSwitchFillOnPointerOver"]=ActionHover;
        app.Resources["ToggleSwitchFillOnPressed"]=ActionPressed;
        app.Resources["TextControlSelectionHighlightColor"]=Action;
    }
}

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

public sealed partial class MainWindow : Window
{
    private readonly bool[] folded = new bool[3];
    private readonly Grid[] panes = new Grid[3];
    private readonly Control[] rails = new Control[3];
    private readonly Button[] toggles = new Button[3];
    private readonly Grid[] headers = new Grid[3];
    private Button? maximizeButton;
    private ContinuousCard composer=null!;
    private Grid composeGroup=null!;
    private readonly TranslateTransform glide=new();
    private static readonly IBrush Side=Palette.Sidebar;

    private Grid Workspace()
    {
        folded[0]=Width<1070;
        split.ColumnDefinitions=new ColumnDefinitions("*,*,*");
        var nav=HistoryPane();
        var camera=CameraPane();camera.Margin=new(Space.Lg,Space.Xs,Space.Lg,Space.Lg);
        var chat=ConversationPane();
        var brand=Row(Space.Sm+1,AppArt.Picture("AppLogo",AppArt.Mark,30),Label("太爷搜题",17,Ink,FontWeight.Bold));
        CreatePane(0,"History","历史对话","sidebar-left","sidebar-left",brand,nav);
        CreatePane(1,"Camera","拍照区","sidebar-camera","camera",Row(Space.Sm,Icon("camera",18,Accent),Label("拍照搜题",15,Ink,FontWeight.SemiBold)),camera);
        var chatHeading=Cells("*,Auto","Auto",(titleText,0,0),(contextMeterButton,1,0));
        contextMeterButton.Margin=new(Space.Sm,0,0,0);
        CreatePane(2,"Chat","解题区","sidebar-right","sidebar-right",chatHeading,chat);
        var minBtn=CaptionButton("win-min","最小化",()=>WindowState=WindowState.Minimized);
        maximizeButton=CaptionButton("win-max","最大化",Maximize,"MaximizeWindow");
        var closeBtn=CaptionButton("win-close","关闭",Close,"CloseWindow",isClose:true);
        UpdateCaptionIcons();
        var buttons=Row(0,minBtn,maximizeButton,closeBtn);
        buttons.VerticalAlignment=VerticalAlignment.Top;
        buttons.HorizontalAlignment=HorizontalAlignment.Right;
        var content=new Grid {Children={split,buttons}};
        split.SizeChanged+=(_,e)=>SizePanes(e.NewSize.Width);
        SizePanes(Width);
        return content;
    }

    private static Button CaptionButton(string icon,string tip,Action action,string? id=null,bool isClose=false)
    {
        var b=ButtonOf(Icon(icon,20,Ink,1.25),action,tip,id);
        b.Width=46; b.Height=32;
        b.Padding=new(0);
        b.CornerRadius=new(0);
        b.Cursor=Cursor.Default;
        if(isClose)
        {
            b.Classes.Remove("action");
            var closeHover=new SolidColorBrush(Color.Parse("#C42B1C"));
            var closePressed=new SolidColorBrush(Color.Parse("#B22719"));
            b.Resources["ButtonBackgroundPointerOver"]=closeHover;
            b.Resources["ButtonBackgroundPressed"]=closePressed;
            b.PointerEntered+=(_,_)=>b.Content=Icon(icon,20,Palette.OnAction,1.25);
            b.PointerExited+=(_,_)=>b.Content=Icon(icon,20,Ink,1.25);
        }
        return b;
    }

    private void UpdateCaptionIcons()
    {
        if(maximizeButton==null) return;
        bool maxed=WindowState==WindowState.Maximized;
        maximizeButton.Content=Icon(maxed?"win-restore":"win-max",20,Ink,1.25);
        ToolTip.SetTip(maximizeButton,maxed?"向下还原":"最大化");
    }

    private void CreatePane(int index,string id,string caption,string foldIcon,string openIcon,Control heading,Control body)
    {
        var tip=index==0 ? "收起历史对话 · Ctrl+B" : "收起"+caption;
        var fold=IconButton(foldIcon,tip,()=>Fold(index,true),"Fold"+id,size:20,color:Muted);
        fold.Content=Icon(foldIcon,20,Muted,1.45);
        toggles[index]=fold;
        var options=index==0?Row(Space.Xs,IconButton("search","搜索对话",Search,"Search",size:18),fold):fold as Control;
        var header=index==2?Cells("Auto,*","*",(fold,0,0),(heading,1,0))
            :Cells("*,Auto","*",(heading,0,0),(options,1,0));
        if(index==2) heading.Margin=new(Space.Sm,0,0,0);
        header.Background=Brushes.Transparent;headers[index]=header;
        header.PointerPressed+=(_,e)=>
        {
            if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if(e.ClickCount==2) Maximize();else BeginMoveDrag(e);
        };
        var full=Cells("*",$"{Space.HeaderHeight},*",(header,0,0),(body,0,1));panes[index]=full;
        var openTip=index==0 ? "展开历史对话 · Ctrl+B" : "展开"+caption;
        var open=IconButton(openIcon,openTip,()=>Fold(index,false),"Open"+id,size:20,color:Ink);
        if(openIcon.StartsWith("sidebar-",StringComparison.Ordinal)) open.Content=Icon(openIcon,20,Ink,1.45);
        var rail=Col(Space.Md,open.Center());
        if(index==0)
        {
            rail.Children.Add(IconButton("new","新建对话 · Ctrl+N",()=>Switch(new())).Center());
            rail.Children.Add(IconButton("book","学习记忆与错题本",OpenMemoryCenter).Center());
            rail.Children.Add(IconButton("settings","设置",Settings).Center());
        }
        rails[index]=rail;
        var shell=new Border {Background=index==0?Side:index==1?Palette.Canvas:Surface,BorderBrush=Line,
            BorderThickness=new(0,0,index==2?0:1,0),ClipToBounds=true,Child=new Grid {Children={full,rail}}};
        Grid.SetColumn(shell,index);split.Children.Add(shell);
    }

    private void RevealChat() { if(folded[2]) Fold(2,false); }
    private void Fold(int index,bool hide)
    {
        if(folded[index]==hide || hide && folded.Count(x=>!x)==1) return;
        folded[index]=hide;
        if(index==1) SetCameraCollapsed(hide);
        SizePanes(Bounds.Width);
        if(!hide)
        {
            var move=new TranslateTransform(index==2?14:-14,0);
            panes[index].RenderTransform=move;
            move.Transitions=[new Avalonia.Animation.DoubleTransition {Property=TranslateTransform.XProperty,
                Duration=TimeSpan.FromMilliseconds(190),Easing=new Avalonia.Animation.Easings.CubicEaseOut()}];
            move.X=0;
        }
    }

    private void SizePanes(double width)
    {
        int open=folded.Count(v=>!v);
        int last=Array.FindLastIndex(folded,v=>!v);
        for(int i=0;i<3;i++)
        {
            panes[i].IsVisible=!folded[i]; rails[i].IsVisible=folded[i];
            rails[i].Margin=new(0,i>last?Space.HeaderHeight:(Space.HeaderHeight-Space.IconButtonSize)/2,0,0);
            toggles[i].IsEnabled=open>1;
            headers[i].Margin=new(Space.Lg,0,i==last?Math.Max(Space.Lg,148-(2-i)*46):Space.Lg,0);
            var col=split.ColumnDefinitions[i];
            if(folded[i]) col.Width=new GridLength(46);
            else if(i==0 && open>1) col.Width=new GridLength(Math.Clamp(width*.18,222,264));
            else col.Width=new GridLength(i==1?38:62,GridUnitType.Star);
        }
    }

    private Control ConversationPane()
    {
        var greeting=Label("今天想解哪道题？",29,Ink,FontWeight.SemiBold);
        var mark=AppArt.Picture("WelcomeMark",AppArt.Mark,46);
        mark.Margin=new(0,2,0,0);
        welcome=Row(Space.Md+2,mark,greeting);
        welcome.Margin=new(2,0,0,Space.Xxl);
        feed.Content=messages; feed.HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        var left=Row(Space.Sm,toolsButton,modeButton,forceSearchChip);
        left.HorizontalAlignment=HorizontalAlignment.Left;
        var tools=Row(Space.Sm,models,voiceButton,send);
        tools.HorizontalAlignment=HorizontalAlignment.Right;
        var actions=Cells("*,Auto","Auto,Auto",(left,0,0),(tools,1,0));
        actions.SizeChanged+=(_,e)=>
        {
            bool narrow=e.NewSize.Width<485;
            Grid.SetColumnSpan(left,narrow?2:1);
            Grid.SetColumnSpan(tools,narrow?2:1);
            Grid.SetRow(tools,narrow?1:0);Grid.SetColumn(tools,narrow?0:1);
            tools.Margin=new(0,narrow?Space.Sm:0,0,0);
        };
        composer=new ContinuousCard
        {
            Name="Composer",
            Child=Col(Space.Sm+2,switchDraft,thumbnail,input,actions),
            CornerRadius=Space.RadiusXl,
            Background=Surface,
            BorderBrush=Line,
            BorderThickness=1,
            Padding=new(Space.Lg,Space.Lg,Space.Lg-2,Space.Lg-2),
            Elevation=true
        };
        input.GotFocus+=(_,_)=>composer.BorderBrush=Palette.Focus;
        input.LostFocus+=(_,_)=>composer.BorderBrush=Line;
        composeGroup=Cells("*","Auto,Auto",(welcome,0,0),(composer,0,1));
        composeGroup.RenderTransform=glide;
        var footer=Label("AI 生成的解答，请核对关键步骤",12,Muted).Center();
        footer.Margin=new(0,Space.Md,0,Space.Lg);
        var body=new Grid {Children={feed,composeGroup}};
        composer.SizeChanged+=(_,_)=>UpdateFeedInset();
        var pane=Cells("*","*,Auto",(body,0,0),(footer,0,1));
        pane.MaxWidth=820;pane.Margin=new(Space.Xxl+Space.Sm,0,Space.Xxl+Space.Sm,0);return pane;
    }

    private void UpdateFeedInset()=>feed.Margin=new(0,0,0,composer.Bounds.Height+13);
    private void PositionComposer(bool empty)
    {
        bool wasEmpty=welcome.IsVisible;
        welcome.IsVisible=empty;feed.IsVisible=!empty;
        composeGroup.VerticalAlignment=empty?VerticalAlignment.Center:VerticalAlignment.Bottom;
        composeGroup.Margin=new(0,0,0,empty?65:0);
        if(wasEmpty && !empty && composeGroup.Bounds.Height>0)
        {
            glide.Transitions=null;glide.Y=-Math.Min(250,Bounds.Height*.28);
            glide.Transitions=[new Avalonia.Animation.DoubleTransition { Property=TranslateTransform.YProperty,
                Duration=TimeSpan.FromMilliseconds(260),Easing=new Avalonia.Animation.Easings.CubicEaseOut()}];
            glide.Y=0;
        }
        UpdateFeedInset();
    }
}

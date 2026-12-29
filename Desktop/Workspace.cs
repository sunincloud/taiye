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
    private Border composer=null!;
    private Grid composeGroup=null!;
    private readonly TranslateTransform glide=new();
    private static readonly IBrush Side=Brush("#F7F8FA");

    private Grid Workspace()
    {
        folded[0]=Width<1120;
        split.ColumnDefinitions=new ColumnDefinitions("*,*,*");
        var nav=HistoryPane();
        var camera=CameraPane();camera.Margin=new(12,0,12,14);
        var chat=ConversationPane();
        var brand=Row(6,AppArt.Picture("AppLogo",AppArt.Mark,28),Label("太爷搜题",17,Ink,FontWeight.Bold));
        CreatePane(0,"History","历史对话","menu",brand,nav);
        CreatePane(1,"Camera","摄像头","camera",Row(8,Icon("camera",18,Muted),Label("拍照搜题",14,Ink,FontWeight.Medium)),camera);
        CreatePane(2,"Chat","解题","chat",titleText,chat);
        var buttons=Row(3,IconButton("min","最小化",()=>WindowState=WindowState.Minimized),
            IconButton("max","最大化或还原",Maximize),IconButton("close","关闭",Close));
        buttons.HorizontalAlignment=HorizontalAlignment.Right;buttons.VerticalAlignment=VerticalAlignment.Top;
        buttons.Margin=new(0,11,12,0);
        var content=new Grid {Children={split,buttons}};
        split.SizeChanged+=(_,e)=>SizePanes(e.NewSize.Width);
        SizePanes(Width);
        return content;
    }

    private void CreatePane(int index,string id,string caption,string icon,Control heading,Control body)
    {
        var fold=IconButton("fold","收起"+caption,()=>Fold(index,true),"Fold"+id);
        fold.Content=Icon("fold",18,Muted);toggles[index]=fold;
        var options=index==0?Row(1,IconButton("search","搜索对话",Search,"Search"),fold):fold as Control;
        var header=index==2?Cells("Auto,*","*",(fold,0,0),(heading,1,0))
            :Cells("*,Auto","*",(heading,0,0),(options,1,0));
        if(index==2) heading.Margin=new(7,0,0,0);
        header.Background=Brushes.Transparent;headers[index]=header;
        header.PointerPressed+=(_,e)=>
        {
            if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if(e.ClickCount==2) Maximize();else BeginMoveDrag(e);
        };
        var full=Cells("*","56,*",(header,0,0),(body,0,1));panes[index]=full;
        var open=IconButton(icon,"展开"+caption,()=>Fold(index,false),"Open"+id);
        var rail=Col(14,open.Center());
        if(index==0)
        {
            rail.Children.Add(IconButton("new","新建对话",()=>Switch(new())).Center());
            rail.Children.Add(IconButton("settings","设置",Settings).Center());
        }
        rails[index]=rail;
        var shell=new Border {Background=index==0?Side:White,BorderBrush=Brush("#ECEEF2"),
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
            rails[i].Margin=new(0,i>last?65:12,0,0);
            toggles[i].IsEnabled=open>1;
            headers[i].Margin=new(i==2?8:18,0,i==last?Math.Max(12,128-(2-i)*52):10,0);
            var col=split.ColumnDefinitions[i];
            if(folded[i]) col.Width=new GridLength(52);
            else if(i==0 && open>1) col.Width=new GridLength(Math.Clamp(width*.18,196,258));
            else col.Width=new GridLength(i==1?39:61,GridUnitType.Star);
        }
    }

    private Control ConversationPane()
    {
        welcome=Label("嗨！今天想解哪道题？",25,Ink,FontWeight.SemiBold).Center();
        welcome.Margin=new(0,0,0,26);
        feed.Content=messages; feed.HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        var left=Row(7,modeButton,thinking);
        var tools=Row(5,models,IconButton("clip","上传图片",Import,"Import"),send);
        tools.HorizontalAlignment=HorizontalAlignment.Right;
        var actions=Cells("*,Auto","Auto,Auto",(left,0,0),(tools,1,0));
        actions.SizeChanged+=(_,e)=>
        {
            bool narrow=e.NewSize.Width<447;
            Grid.SetRow(tools,narrow?1:0);Grid.SetColumn(tools,narrow?0:1);
            tools.Margin=new(0,narrow?5:0,0,0);
        };
        composer=Card(Col(7,switchDraft,thumbnail,input,actions),23,White,"0 4 18 0 #0C193766, 0 1 3 0 #080F172A");
        composer.Name="Composer";composer.Padding=new(13,13,12,12); composer.BorderBrush=Brush("#DDE1E9"); composer.BorderThickness=new(1);
        input.GotFocus+=(_,_)=>composer.BorderBrush=Brush("#95B9F5");
        input.LostFocus+=(_,_)=>composer.BorderBrush=Brush("#DDE1E9");
        composeGroup=Cells("*","Auto,Auto",(welcome,0,0),(composer,0,1));
        composeGroup.RenderTransform=glide;
        var footer=Label("内容由 AI 生成，请核对关键步骤",11,Brush("#9197A2")).Center();
        footer.Margin=new(0,10,0,13);
        var body=new Grid {Children={feed,composeGroup}};
        composer.SizeChanged+=(_,_)=>UpdateFeedInset();
        var pane=Cells("*","*,Auto",(body,0,0),(footer,0,1));
        pane.MaxWidth=820;pane.Margin=new(22,0,25,0);return pane;
    }

    private void UpdateFeedInset()=>feed.Margin=new(0,0,0,composer.Bounds.Height+13);
    private void PositionComposer(bool empty)
    {
        bool wasEmpty=welcome.IsVisible;
        welcome.IsVisible=empty;feed.IsVisible=!empty;
        composeGroup.VerticalAlignment=empty?VerticalAlignment.Center:VerticalAlignment.Bottom;
        composeGroup.Margin=new(0,0,0,empty?46:0);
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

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
    private readonly string? preferencesPath;
    private readonly HttpClient http;
    private readonly History? history;
    private readonly List<Chat> chats = [];
    private Chat current = new();
    private string endpoint="", secret="", model="gpt-6-astra";
    private bool persist=true, autoCamera=true;
    private readonly Grid layers=new(), split=new();
    private readonly Border overlay=new() { IsVisible=false };
    private readonly TextBlock titleText=Label("新对话",14,Ink,FontWeight.Medium);
    private readonly TextBlock notice=Label("",13,White);
    private readonly Border toast;
    private readonly StackPanel messages=new() { Spacing=22, Margin=new(10,20,12,16) };
    private readonly ScrollViewer feed=new();
    private readonly TextBox input=new() { Name="Question",Watermark="输入题目，或上传一张题目图片…",
        AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=51,MaxHeight=126,
        BorderThickness=new(0),Padding=new(5,4),FontSize=15,Background=Brushes.Transparent };
    private readonly Button send, models, modeButton;
    private readonly Border thumbnail=new() { IsVisible=false,Margin=new(6,0,0,8) };
    private readonly string[] modes=["分步解答","只给提示","直接回答"];
    private int mode;
    private Control welcome=null!;
    private int effort=2;
    private bool autoFold=true, sendEffort=true;
    private readonly Button thinking;
    private int noticeId;

    public MainWindow(string? folder, HttpClient client, bool startCamera=true, string? configDirectory=null)
    {
        http=client;
        if(folder!=null)
        {
            history=new History(folder);
            preferencesPath=Path.Combine(folder,"preferences.json");
        }
        else persist=false;
        Title="太爷搜题"; Width=1350; Height=806; MinWidth=900; MinHeight=560;
        Icon=new WindowIcon(AppArt.Mark);
        FontFamily=new FontFamily(OperatingSystem.IsWindows()?"Microsoft YaHei UI, Segoe UI":"WenQuanYi Micro Hei, Noto Sans CJK SC, sans-serif");
        if((Screens.Primary ?? Screens.All.FirstOrDefault()) is { } display)
        {
            var work=display.WorkingArea.Size.ToSize(display.Scaling);
            MinWidth=Math.Min(MinWidth,work.Width); MinHeight=Math.Min(MinHeight,work.Height);
            Width=Math.Clamp(work.Width-32,MinWidth,Width);
            Height=Math.Clamp(work.Height-32,MinHeight,Height);
        }
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        SystemDecorations=SystemDecorations.None; CanResize=true; Background=White;
        StyleButtons(this);
        input.Resources["TextControlBorderBrushFocused"]=Brushes.Transparent;
        input.Resources["TextControlBackgroundFocused"]=Brushes.Transparent;
        input.Resources["TextControlBackgroundPointerOver"]=Brushes.Transparent;
        input.Resources["TextControlBorderThemeThicknessFocused"]=new Thickness(0);
        input.FocusAdorner=null;
        toast=Card(notice,14,Ink,"0 4 16 0 #22000000");
        toast.Padding=new(17,10); toast.VerticalAlignment=VerticalAlignment.Top; toast.Center();
        toast.Margin=new(12,60,12,0); toast.IsVisible=false; toast.IsHitTestVisible=false;
        LoadLocal(configDirectory??AppContext.BaseDirectory);
        send=ButtonOf(Icon("up",19,White,2.3),Submit,"发送 · Enter","Send");
        switchDraft=ButtonOf(Label("切换草稿",13,Blue),SwitchDraft,"切换到另一道题的草稿","SwitchDraft");
        send.Classes.Remove("action");
        send.Resources["ButtonBackgroundPointerOver"]=Brush("#275FC9");
        send.Resources["ButtonBackgroundPressed"]=Ink;
        send.Width=send.Height=36; send.Padding=new(0); send.CornerRadius=new(18);
        models=ButtonOf(Label(""),ChooseModel,"选择模型","Models");
        modeButton=ButtonOf(Label(""),ChooseMode,"解题方式","Mode");
        thinking=ButtonOf(Label(""),ShowEffort,"调节思考强度","Thinking");
        RefreshControls();
        layers.Children.Add(Workspace());
        layers.Children.Add(overlay); layers.Children.Add(toast);
        Content=layers;
        AddHandler(PointerPressedEvent,(_,e)=>
        {
            if(WindowState!=WindowState.Normal || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            var p=e.GetPosition(this);
            var edge=(p.X<5?-1:p.X>Bounds.Width-5?1:0,p.Y<5?-1:p.Y>Bounds.Height-5?1:0) switch
            {
                (-1,-1)=>WindowEdge.NorthWest,(1,-1)=>WindowEdge.NorthEast,
                (-1,1)=>WindowEdge.SouthWest,(1,1)=>WindowEdge.SouthEast,
                (-1,0)=>WindowEdge.West,(1,0)=>WindowEdge.East,
                (0,-1)=>WindowEdge.North,(0,1)=>WindowEdge.South,_=>(WindowEdge?)null
            };
            if(edge is { } value) { BeginResizeDrag(value,e);e.Handled=true; }
        },Avalonia.Interactivity.RoutingStrategies.Tunnel);
        input.TextChanged+=(_,_)=>RefreshControls();
        BindSubmitKeys();
        KeyDown+=(_,e)=>
        {
            if(e.Key==Key.Escape)
            {
                if(overlay.IsVisible) Dismiss(); else StopRequest();
                e.Handled=true;
            }
            else if(e.Key==Key.N && e.KeyModifiers==KeyModifiers.Control && !overlay.IsVisible) Switch(new());
        };
        Opened+=(_,_)=>
        {
            if(history==null) Notify("存储位置不可用，本次对话和设置仅保留在内存中");
            if(startCamera && autoCamera) StartCamera(); else CameraState("摄像头已关闭");
        };
        Closed+=(_,_)=> { StopRequest(); cameraCts?.Cancel(); previewBitmap?.Dispose(); };
        PopulateHistory();SetEmpty();
    }


    private void Maximize() => WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;


    private static string ModelName(string id)=>id switch
    {
        "gpt-6-astra"=>"6.0 Astra", "gpt-6.2-astra"=>"6.2 Astra", "gpt-6.3-astra"=>"6.3 Astra", _=>id
    };
    private void RefreshControls()
    {
        bool busy=request!=null;
        switchDraft.IsVisible=!busy && drafts.Count>0;
        send.IsEnabled=busy || !string.IsNullOrWhiteSpace(input.Text) || attachment!=null;
        send.Background=busy?Ink:Blue;
        send.Content=busy?new Border {Width=12,Height=12,CornerRadius=new(2),Background=White}:Icon("up",19,White,2.3);
        ToolTip.SetTip(send,busy?"停止回答":"发送 · Enter");
        var name=Label(ModelName(model),13,Ink,FontWeight.Medium); name.MaxWidth=108;
        models.Content=Row(4,name,Icon("down",13,Muted));
        models.Padding=new(5,6);
        modeButton.Content=Row(5,Icon(new[]{"steps","hint","quick"}[mode],16,Blue),Label(modes[mode],13,Blue));
        thinking.Content=Row(5,Icon("orbit",17,Blue),Label(sendEffort?"思考 · "+Levels[effort]:"思考 · 默认",13,Blue));
        foreach(var b in new[]{modeButton,thinking})
        {
            b.Background=Brush("#F2F7FF");b.CornerRadius=new(17);b.BorderBrush=Brush("#C8DEFF");
            b.BorderThickness=new(1);b.Padding=new(10,6);b.IsEnabled=!busy;b.Resources["ButtonBackgroundDisabled"]=Brush("#F4F7FC");
        }
        models.Resources["ButtonBackgroundDisabled"]=Brushes.Transparent;models.IsEnabled=!busy;
    }
    private static readonly string[] Levels=["低","中","高","极高"];
    private static readonly string[] EffortIds=["low","medium","high","xhigh"];
    private void ShowEffort()
    {
        if(!sendEffort) { Settings(true);return; }
        var popup=new Flyout {Placement=PlacementMode.TopEdgeAlignedLeft};
        var slider=EffortSlider(effort,value=>
        {
            if(request!=null || value==effort) return;
            effort=value;RefreshControls();SavePreferences();
        });
        var panel=Col(12,slider,Label("实际推理强度取决于模型及服务支持。",12,Muted));
        panel.Width=286;popup.Content=panel;popup.ShowAt(thinking);
    }
    private void ChooseMode()=>ShowOptions(modeButton,modes,modes[mode],s=>{mode=Array.IndexOf(modes,s);RefreshControls();});
    private void ShowOptions(Button anchor,IEnumerable<string> values,string selected,Action<string> select)
    {
        var menu=new ContextMenu {MaxHeight=340};
        foreach(var value in values.Distinct())
        {
            var item=new MenuItem {Header=ModelName(value),Icon=value==selected?Icon("check",16,Blue):null};
            item.Click+=(_,_)=>select(value); menu.Items.Add(item);
        }
        menu.Placement=Avalonia.Controls.PlacementMode.Top; menu.Open(anchor);
    }
    private string[] modelList=["gpt-6-astra","gpt-6.2-astra","gpt-6.3-astra"];
    private async void ChooseModel()
    {
        var options=modelList;
        if(secret.Length>0 && !loadedModels)
        {
            using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var original=endpoint;
            models.IsEnabled=false; models.Content=Label("读取模型…",13,Muted);
            try
            {
                var ids=await new Taiye.AI.Solver(http,endpoint,secret).ModelsAsync(cts.Token);
                if(original!=endpoint) return;
                if(ids.Length>0) { options=modelList=ids.OrderByDescending(x=>x.Contains("astra")).ToArray(); loadedModels=true; }
            }
            catch { Notify("模型列表暂不可用，显示常用模型"); }
            finally { RefreshControls(); }
        }
        if(IsVisible && !overlay.IsVisible && request==null) ShowOptions(models,options.Prepend(model),model,s=>{model=s;RefreshControls();SavePreferences();});
    }
    private bool loadedModels;
    private async void Notify(string text)
    {
        int id=++noticeId; notice.Text=text;toast.IsVisible=true;
        await Task.Delay(3400); if(id==noticeId) toast.IsVisible=false;
    }
}

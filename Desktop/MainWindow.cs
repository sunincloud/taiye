using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Taiye.Storage;
using Taiye.AI;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

public sealed partial class MainWindow : Window
{
    private readonly string? preferencesPath;
    private readonly HttpClient http;
    private readonly History? history;
    private readonly LearningMemory? learningMemory;
    private MemorySnapshot memorySnapshot = new();
    private readonly CredentialStore? credentialStore;
    private readonly McpHost mcpHost;
    private readonly List<McpServerConfig> mcpServers = [];
    private readonly List<Chat> chats = [];
    private Chat current = new();
    private bool persist=true, autoCamera=true, rememberKey=true;
    private string? presetKey;
    private readonly Grid layers=new(), split=new();
    private readonly Border overlay=new() { IsVisible=false };
    private readonly TextBlock titleText=Label("新对话",16,Ink,FontWeight.SemiBold);
    private readonly TextBlock notice=Label("",13,Palette.ToastText);
    private readonly Border toast;
    private readonly StackPanel messages=new() { Spacing=Space.Xl+2, Margin=new(0,Space.Lg,Space.Lg-2,Space.Lg) };
    private readonly ScrollViewer feed=new();
    private readonly TextBox input=new() { Name="Question",Watermark="输入题目或上传图片…",
        AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=51,MaxHeight=126,
        BorderThickness=new(0),Padding=new(3,4),FontSize=16,Background=Brushes.Transparent };
    private readonly Button send, models, modeButton, toolsButton, forceSearchChip, voiceButton, contextMeterButton;
    private readonly VoicePlayer voicePlayer = new();
    private readonly VoiceRecorder voiceRecorder = new();
    private bool cloudTts;
    private bool webSearchEnabled = true;
    private bool forceWebSearch;
    private bool agentToolsEnabled = true;
    private bool mcpRequireApproval = true;
    private WebSearchMode webSearchMode = WebSearchMode.Auto;
    private LocalSearchEngine localSearchEngine = LocalSearchEngine.Auto;
    private string searxngUrl = "";
    private bool webSearchFetchPages = true;
    private Flyout? activeFlyout;
    private readonly Border thumbnail=new() { IsVisible=false,Margin=new(0,0,0,4) };
    private readonly string[] modes=["分步解答","只给提示","直接回答","出题练习"];
    private int mode;
    private Control welcome=null!;
    private bool autoFold=true;
    private int noticeId;

    public MainWindow(string? folder, HttpClient client, bool startCamera=true, string? configDirectory=null)
    {
        http=client;
        mcpHost=new McpHost(client);
        if(folder!=null)
        {
            history=new History(folder);
            learningMemory=new LearningMemory(folder);
            credentialStore=new CredentialStore(folder);
            preferencesPath=Path.Combine(folder,"preferences.json");
        }
        else { persist=false; rememberKey=false; }
        Title="太爷搜题"; Width=1360; Height=824; MinWidth=900; MinHeight=560;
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
        CanResize=true; Background=Palette.Canvas;
        if(OperatingSystem.IsWindows())
        {
            // Keep full Win32 frame with extended client area so Windows 11 provides native DWM rounded corners,
            // shadow, Snap Layouts and smooth native edge/corner resizing.
            SystemDecorations=SystemDecorations.Full;
            ExtendClientAreaToDecorationsHint=true;
            ExtendClientAreaChromeHints=ExtendClientAreaChromeHints.NoChrome;
            ExtendClientAreaTitleBarHeightHint=-1;
            PropertyChanged+=(_,e)=>
            {
                if(e.Property==WindowStateProperty || e.Property==OffScreenMarginProperty)
                {
                    Padding=WindowState==WindowState.Maximized ? OffScreenMargin : new Thickness(0);
                    UpdateCaptionIcons();
                }
            };
        }
        else
        {
            SystemDecorations=SystemDecorations.None;
            PropertyChanged+=(_,e)=>{ if(e.Property==WindowStateProperty) UpdateCaptionIcons(); };
        }
        StyleButtons(this);
        input.Resources["TextControlPlaceholderForeground"]=Muted;
        input.Resources["TextControlPlaceholderForegroundFocused"]=Muted;
        input.Resources["TextControlBorderBrushFocused"]=Brushes.Transparent;
        input.Resources["TextControlBackgroundFocused"]=Brushes.Transparent;
        input.Resources["TextControlBackgroundPointerOver"]=Brushes.Transparent;
        input.Resources["TextControlBorderThemeThicknessFocused"]=new Thickness(0);
        input.FocusAdorner=null;
        toast=Card(notice,14,Palette.Toast,"0 4 16 0 #22000000");
        toast.Padding=new(17,10); toast.VerticalAlignment=VerticalAlignment.Top; toast.Center();
        toast.Margin=new(12,60,12,0); toast.IsVisible=false; toast.IsHitTestVisible=false;
        LoadLocal(configDirectory??AppContext.BaseDirectory);
        send=ButtonOf(Icon("up",19,Palette.OnAction,2.3),Submit,"发送 · Enter","Send");
        switchDraft=ButtonOf(Label("切换草稿",13,Accent),SwitchDraft,"切换到另一道题的草稿","SwitchDraft");
        send.Classes.Remove("action");
        send.Resources["ButtonBackgroundDisabled"]=Palette.Disabled;
        send.Resources["ButtonBackgroundPointerOver"]=Palette.ActionHover;
        send.Resources["ButtonBackgroundPressed"]=Palette.ActionPressed;
        send.Width=send.Height=Space.ControlHeight; send.Padding=new(0); send.CornerRadius=new(Space.RadiusMd);
        models=ButtonOf(Label(""),ChooseModel,"模型与思考强度","Models");
        modeButton=ButtonOf(Label(""),ChooseMode,"解题方式","Mode");
        toolsButton=IconButton("plus","上传图片/文档或强制联网搜索",OpenComposerTools,"ComposerTools",size:19,color:Ink);
        toolsButton.Width=toolsButton.Height=Space.ControlHeight;
        forceSearchChip=ButtonOf(Label(""),()=>{ forceWebSearch=false; RefreshControls(); },"点击取消强制联网（恢复 AI 自主联网）","ForceWebSearchChip");
        contextMeterButton=ButtonOf(Label(""),ShowContextPopover,"查看会话上下文占用与工具状态（可手动压缩）","ContextMeter");
        contextMeterButton.Padding=new(9,5); contextMeterButton.CornerRadius=new(8); contextMeterButton.Height=30;
        voiceButton=IconButton("mic","语音输入（支持说完自动停顿转文字）",ToggleVoiceInput,"VoiceInput",size:18,color:Muted);
        voiceButton.Width=voiceButton.Height=Space.ControlHeight;
        voiceRecorder.SilenceDetected+=()=>Dispatcher.UIThread.Post(()=>{ if(voiceRecorder.IsRecording) ToggleVoiceInput(); });
        RefreshControls();
        layers.Children.Add(Workspace());
        layers.Children.Add(overlay); layers.Children.Add(toast);
        Content=layers;
        if(!OperatingSystem.IsWindows())
        {
            WindowEdge? ResizeEdge(Point p) =>
                (p.X<6?-1:p.X>Bounds.Width-6?1:0,p.Y<6?-1:p.Y>Bounds.Height-6?1:0) switch
                {
                    (-1,-1)=>WindowEdge.NorthWest,(1,-1)=>WindowEdge.NorthEast,
                    (-1,1)=>WindowEdge.SouthWest,(1,1)=>WindowEdge.SouthEast,
                    (-1,0)=>WindowEdge.West,(1,0)=>WindowEdge.East,
                    (0,-1)=>WindowEdge.North,(0,1)=>WindowEdge.South,_=>(WindowEdge?)null
                };
            AddHandler(PointerMovedEvent,(_,e)=>
            {
                if(WindowState!=WindowState.Normal) { Cursor=Cursor.Default; return; }
                Cursor=ResizeEdge(e.GetPosition(this)) switch
                {
                    WindowEdge.NorthWest or WindowEdge.SouthEast=>new Cursor(StandardCursorType.TopLeftCorner),
                    WindowEdge.NorthEast or WindowEdge.SouthWest=>new Cursor(StandardCursorType.TopRightCorner),
                    WindowEdge.West or WindowEdge.East=>new Cursor(StandardCursorType.SizeWestEast),
                    WindowEdge.North or WindowEdge.South=>new Cursor(StandardCursorType.SizeNorthSouth),
                    _=>Cursor.Default
                };
            },Avalonia.Interactivity.RoutingStrategies.Tunnel);
            AddHandler(PointerPressedEvent,(_,e)=>
            {
                if(WindowState!=WindowState.Normal || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
                if(ResizeEdge(e.GetPosition(this)) is { } value) { BeginResizeDrag(value,e);e.Handled=true; }
            },Avalonia.Interactivity.RoutingStrategies.Tunnel);
        }
        input.TextChanged+=(_,_)=>RefreshControls();
        BindSubmitKeys();
        KeyDown+=(_,e)=>
        {
            if(e.Key==Key.Escape)
            {
                if(activeFlyout?.IsOpen==true) activeFlyout.Hide();
                else if(overlay.IsVisible) Dismiss(); else StopRequest();
                e.Handled=true;
            }
            else if(e.Key==Key.N && e.KeyModifiers==KeyModifiers.Control && !overlay.IsVisible) Switch(new());
            else if(e.Key==Key.B && e.KeyModifiers==KeyModifiers.Control && !overlay.IsVisible) { Fold(0,!folded[0]); e.Handled=true; }
        };
        Opened+=(_,_)=>
        {
            if(history==null) Notify("存储位置不可用，本次对话和设置仅保留在内存中");
            if(startCamera && autoCamera) StartCamera(); else CameraState("摄像头已关闭");
        };
        Closed+=(_,_)=> { discovery?.Cancel(); StopRequest(); voicePlayer.Dispose(); voiceRecorder.Dispose(); cameraCts?.Cancel(); previewBitmap?.Dispose(); _=mcpHost.DisposeAsync(); };
        PopulateHistory();SetEmpty();
    }


    private void Maximize() => WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;


    private void RefreshControls()
    {
        bool busy=request!=null;
        switchDraft.IsVisible=!busy && drafts.Count>0;
        send.IsEnabled=busy || !string.IsNullOrWhiteSpace(input.Text) || HasAttachments;
        send.Background=busy?Palette.DangerAction:Palette.Action;
        send.Content=busy?new Border {Width=12,Height=12,CornerRadius=new(2),Background=Palette.OnAction}:Icon("up",20,Palette.OnAction,2.3);
        ToolTip.SetTip(send,busy?"停止回答":"发送 · Enter");

        var name=Label(service.Model.Length==0?"选择模型":service.Model,13,Ink,FontWeight.Medium);
        name.MaxWidth=154;
        var level=Label(Level(service),13,Accent,FontWeight.Medium);
        level.MaxWidth=80;
        level.IsVisible=service.Model.Length>0 && service.Profile.HasOptions;
        var modelChevron=Icon("down",14,Muted); modelChevron.Margin=new(0,1,0,0);
        models.Content=Row(Space.Sm-1,name,level,modelChevron);
        models.Padding=new(Space.Md,Space.Sm);
        models.CornerRadius=new(Space.RadiusMd);
        models.Background=service.Model.Length==0?Selected:Subtle;
        models.MinHeight=modeButton.MinHeight=Space.ControlHeight;
        models.IsEnabled=!busy;
        ToolTip.SetTip(models,service.Provider.DisplayName()+" · "+name.Text+(level.IsVisible?" · "+level.Text:""));

        var modeChevron=Icon("down",13,Accent); modeChevron.Margin=new(0,1,0,0);
        modeButton.Content=Row(6,Icon(modeIcons[mode],16,Accent),Label(modes[mode],13,Accent),modeChevron);
        modeButton.Background=Selected;
        modeButton.CornerRadius=new(Space.RadiusMd);
        modeButton.Padding=new(Space.Md-2,Space.Sm);
        modeButton.IsEnabled=!busy;

        toolsButton.IsEnabled=!busy;
        forceSearchChip.IsVisible=forceWebSearch;
        forceSearchChip.IsEnabled=!busy;
        forceSearchChip.Content=Row(5,Icon("globe",15,Accent),Label("强制联网",13,Accent,FontWeight.Medium),Icon("close",12,Accent));
        forceSearchChip.Background=Selected;
        forceSearchChip.CornerRadius=new(Space.RadiusMd);
        forceSearchChip.Padding=new(Space.Md-2,Space.Sm);
        forceSearchChip.MinHeight=Space.ControlHeight;

        RefreshContextMeter();

        bool rec=voiceRecorder.IsRecording;
        voiceButton.IsEnabled=!busy;
        voiceButton.Background=rec?Palette.DangerFill:Brushes.Transparent;
        voiceButton.Content=Icon(rec?"stop":"mic",18,rec?Palette.Danger:Muted);
        ToolTip.SetTip(voiceButton,rec?"停止录音并转文字":"语音输入");
    }

    private WebSearchOptions CurrentWebSearchOptions() =>
        (webSearchEnabled || forceWebSearch)
            ? new WebSearchOptions(webSearchMode==WebSearchMode.Off?WebSearchMode.Auto:webSearchMode, localSearchEngine, searxngUrl, webSearchFetchPages)
            : WebSearchOptions.Disabled;

    private static string WebSearchModeLabel(WebSearchMode m) => m switch
    {
        WebSearchMode.Native=>"仅模型原生联网",
        WebSearchMode.Local=>"本地免费搜索",
        _=>"智能联网（原生优先）"
    };

    private async void ToggleVoiceInput()
    {
        if(request!=null) return;
        if(!voiceRecorder.IsRecording)
        {
            try
            {
                voicePlayer.Stop();
                voiceRecorder.Start();
                RefreshControls();
                Notify("正在录音，再次点击结束并转文字");
            }
            catch(Exception ex) { Notify(ex.Message); }
            return;
        }
        var wav=voiceRecorder.StopAndGetWav();
        RefreshControls();
        if(wav.Length<=1600) { Notify("录音太短，请重试"); return; }
        Notify("正在识别语音…");
        voiceButton.IsEnabled=false;
        try
        {
            using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(25));
            string recognized="";
            if(service.Ready)
            {
                try { recognized=await service.Solver(http).TranscribeAsync(wav,cts.Token); }
                catch { /* Fall back to local OS speech recognition */ }
            }
            if(string.IsNullOrWhiteSpace(recognized))
                recognized=await VoicePlayer.RecognizeLocalWavAsync(wav,cts.Token);
            if(string.IsNullOrWhiteSpace(recognized))
                Notify("未能识别到清晰语音，请确认已配置支持 Whisper 的服务或系统语音识别");
            else
            {
                input.Text=string.IsNullOrWhiteSpace(input.Text)?recognized:input.Text.TrimEnd()+" "+recognized;
                input.CaretIndex=input.Text.Length;
                input.Focus();
                Notify("语音已转文字");
            }
        }
        catch { Notify("语音识别失败，请重试"); }
        finally { RefreshControls(); }
    }
    private async void Notify(string text)
    {
        int id=++noticeId; notice.Text=text;toast.IsVisible=true;
        await Task.Delay(3400); if(id==noticeId) toast.IsVisible=false;
    }
}

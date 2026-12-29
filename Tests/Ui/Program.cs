using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Taiye.Desktop;

AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
var dir = Path.Combine(Environment.CurrentDirectory, ".test", Guid.NewGuid().ToString());
Directory.CreateDirectory(dir);
var configDir=Path.Combine(dir,"testing-config");
Directory.CreateDirectory(configDir);
var presetFile=Path.Combine(configDir,"文本文件.txt");
File.WriteAllLines(presetFile,["api:https://example.invalid/v1/","key:dummy-test-key"]);
var storageCfg = Path.Combine(dir, "storage-pointer.json");
var win = new MainWindow(dir, new HttpClient(new FakeHandler()), false, configDir, storageCfg);
File.Delete(presetFile);
win.Show();
void Flush() => Dispatcher.UIThread.RunJobs();
T Get<T>(string name) where T:Control => win.GetVisualDescendants().OfType<T>().First(e => e.Name == name && e.IsEffectivelyVisible);
void Click(string name) { Get<Button>(name).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Flush(); }
void Check(bool ok, string msg) { if(!ok) throw new Exception(msg); Console.WriteLine("OK: "+msg); }
Flush();
Check(!Get<Button>("Send").IsEnabled,"empty message disabled");
bool Visible(string name)=>win.GetVisualDescendants().OfType<Control>().Any(x=>x.Name==name && x.IsEffectivelyVisible);
bool HasText(string s)=>win.GetVisualDescendants().OfType<TextBlock>().Any(x=>x.IsEffectivelyVisible && x.Text?.Contains(s)==true);
void Until(Func<bool> done,int ms=1600)
{
    if(done()) return;
    using var deadline=new CancellationTokenSource(ms);
    using var watchdog=DispatcherTimer.Run(()=>{if(done()) deadline.Cancel();return !deadline.IsCancellationRequested;},TimeSpan.FromMilliseconds(25));
    Dispatcher.UIThread.MainLoop(deadline.Token);
    if(!done()) throw new Exception("UI condition timed out");
}
win.Width=1280;win.Height=780;Flush();
if(!Visible("NewChat") && Visible("OpenHistory")) Click("OpenHistory");
Check(Visible("NewChat") && Visible("FoldCamera") && Visible("FoldChat"),"three panes open independently");
Check(win.Icon!=null && Get<Image>("AppLogo").Source!=null,"window and header use supplied logo");
Get<TextBox>("Question").Text="未发送";
Click("FoldHistory");Click("FoldCamera");
Check(!Get<Button>("FoldChat").IsEnabled,"last pane stays open");
Click("OpenHistory");Click("FoldChat");
var railButton=Get<Button>("OpenCamera");
Check(railButton.TranslatePoint(new Point(),win)!.Value.Y>=56,"camera restore clears window buttons when only history is open");
Click("OpenCamera");Click("OpenChat");
Check(Get<TextBox>("Question").Text=="未发送","draft survives collapse");
Click("Settings");
Check(HasText("云里是个太阳"),"attribution in settings");
Click("AppearanceTab");
Check(Visible("AccentColorPicker") && Visible("ColorSpectrum") && Visible("HueSlider"),"interactive color picker visible in appearance page");
Click("DarkTheme");
Get<TextBox>("AccentColor").Text="#9051DC";Flush();
Check(win.ActualThemeVariant==Avalonia.Styling.ThemeVariant.Dark && Get<TextBox>("AccentColor").Text=="#9051DC","live dark and accent preview");
win.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape,Avalonia.Input.RawInputModifiers.None);Flush();
Check(win.ActualThemeVariant==Avalonia.Styling.ThemeVariant.Light,"cancel rolls back appearance");
Click("Settings");Click("AppearanceTab");Check(Visible("AccentColorPicker") && Visible("ColorSpectrum") && Visible("HueSlider"),"interactive color picker visible in appearance page");
Click("DarkTheme");Click("Accent2");Click("Apply");
Check(win.ActualThemeVariant==Avalonia.Styling.ThemeVariant.Dark && File.ReadAllText(Path.Combine(dir,"preferences.json")).Contains("8450C4",StringComparison.OrdinalIgnoreCase),"persist appearance");
Click("Settings");Click("AppearanceTab");Click("ResetTheme");Click("Apply");
Check(win.ActualThemeVariant==Avalonia.Styling.ThemeVariant.Light,"restore default appearance");
Click("Settings");
Click("ContributorsTab");
Check(HasText("云里是个太阳") && HasText("MCHuoRan"),"contributors page shows both contributors");
Click("AboutTab");Check(Get<Image>("AboutLogo").Source!=null,"full logo on about page");
Click("ModelTab");
foreach(var provider in new[]{"OpenAI","DeepSeek","Gemini"})
{
    Click(provider);
    Check(Get<TextBox>("Endpoint").IsReadOnly && Get<TextBox>("Endpoint").Text==
        Taiye.AI.Providers.Address(Enum.Parse<Taiye.AI.Provider>(provider)),"official endpoint "+provider);
    Check(string.IsNullOrEmpty(Get<TextBox>("Secret").Text) && Get<TextBox>("ModelId").Text=="","new provider starts with no credentials or model");
}
Click("Compatible");
Check(!Get<TextBox>("Endpoint").IsReadOnly,"editable compatible address");
Check(!Visible("ManualEffort") && !Visible("EffortSlider"),"configuration has no reasoning controls");
Click("TestConnection");
Until(()=>HasText("连接成功"));
Check(FakeHandler.Count==0,"connection test only requests metadata");
Click("FetchModels");
Until(()=>Visible("Model:demo-vision"));
Click("Model:demo-vision");
Check(Get<TextBox>("ModelId").Text=="demo-vision" && !Visible("EffortValue"),"model settings only manage connection and catalog");
void SetLevel(Avalonia.Input.Key key) { Get<Control>("EffortSlider").RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent=Avalonia.Input.InputElement.KeyDownEvent,Key=key });Flush(); }
Check(Get<TextBox>("Endpoint").Text=="https://example.invalid/v1","preset address is loaded without manual entry");
Check(string.IsNullOrEmpty(Get<TextBox>("Secret").Text) && Get<TextBox>("Secret").Watermark!.Contains("已配置"),"preset is active without exposing token");
Click("Apply");
Click("Models");
Check(Visible("ChooseModel") && Visible("EffortSlider") && !Visible("Thinking"),"one model and reasoning flyout");
Check(Get<TextBlock>("EffortValue").Text=="低","shows actual default reasoning effort instead of generic default");
Click("ResetEffort");
Check(Get<TextBlock>("EffortValue").Text=="低","reset restores actual model effort level");
Click("ChooseModel");
Check(!Visible("ModelSearch") && !Visible("ServiceSettings") && Visible("Model:demo-text"),"quick menu is a list only");
Click("Model:demo-budget");
Check(Visible("RunMode") && Visible("EffortSlider"),"numeric budget and explicit mode are available");
Click("RunMode");Click("RunMode:fast");
SetLevel(Avalonia.Input.Key.End);
var budgetTrack=Get<Control>("EffortSlider");
bool TrackBool(Control c,string prop)=>(bool)c.GetType().GetProperty(prop,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(c)!;
Check(HasText(4096.ToString("N0")) && HasText("快速"),"budget plus mode");
Click("ChooseModel");
Check(!TrackBool(budgetTrack,"IsSettling") && !TrackBool(budgetTrack,"IsStardustRunning"),"switching menu stops previous slider effects");
Click("Model:demo-text");
Check(!Visible("EffortSlider") && !Visible("ManualEffort"),"unsupported effort is hidden");
Click("ChooseModel");Click("Model:demo-vision");
SetLevel(Avalonia.Input.Key.End);
var visionTrack=Get<Control>("EffortSlider");
win.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape,Avalonia.Input.RawInputModifiers.None);
Flush();
Check(!TrackBool(visionTrack,"IsSettling") && !TrackBool(visionTrack,"IsStardustRunning"),"escape immediately stops slider effects before close completes");
Until(()=>!Visible("ChooseModel"));
Check(!Visible("ChooseModel"),"escape dismisses the picker");
Get<TextBox>("Question").Text = "2+3";
Click("Send");
for (int i=0;i<120 && !FakeHandler.Sent;i++) {Thread.Sleep(10);Flush();}
Flush();
Check(FakeHandler.Sent,"submitted via configured client");
Check(FakeHandler.Effort=="xhigh","selected effort reaches server");
Click("RetryAnswer");
Check(FakeHandler.Count==2 && FakeHandler.LastMessages==2,"retry replaces last answer and avoids duplicate context");
Check(win.GetVisualDescendants().OfType<TextBlock>().Any(x=>x.Text?.Contains("答案是 5")==true),"answer displayed");
Check(win.GetVisualDescendants().Any(x=>x.GetType().Name=="MathView" && x.IsEffectivelyVisible),"math is typeset as vector MathView");
Check(Visible("QuizWidget") && Visible("FlashcardsWidget") && Visible("CalculatorWidget"),"Intelligent UI quiz, flashcards and calculator render inline");
Click("QuizOpt:q1:1");
Check(HasText("回答正确") && Visible("QuizExplain:q1"),"fixed-answer quiz grades instantly with explanation");
Click("FlashcardFlip");
Check(HasText("背面"),"flashcard flips on click");
Check(!win.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("**")==true),"bold around display math does not leave raw markup");
Check(!HasText("boxed"),"boxed LaTeX renders without raw markup");
Check(!HasText(@"\Big") && !HasText("$$"),"Big delimiter display formulas render as vector MathView instead of raw LaTeX");
var richType=typeof(MainWindow).Assembly.GetType("Taiye.Desktop.RichText")!;
var formulaMethod=richType.GetMethod("Formula",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
foreach(var tex in new[]
{
    @"\int_0^2 x\,dx=\Big[\frac{x^2}{2}\Big]_0^2=\frac{4}{2}-0=2",
    @"\int_1^3 (3x^2-2x+1)\,dx=\Big[x^3-x^2+x\Big]_1^3=(27-9+3)-(1-1+1)=21-1=20",
    @"F(x)\Big|_a^b = F(b) - F(a)",
    @"\dfrac{\operatorname{sin}(x)}{x} \xrightarrow{x\to 0} 1",
    @"\left(\frac{a}{b} + c"
})
{
    var mv=(Control?)formulaMethod.Invoke(null,[tex,19f,false]);
    Check(mv!=null && mv.Width>10 && mv.Height>10,"vector LaTeX renders cleanly: "+tex[..Math.Min(24,tex.Length)]);
}
Check(HasText("奶蛙智慧 · 用时") && !Visible("RunInfo"),"finished status collapses");
Check(Visible("ReasoningToggle") && !Visible("ReasoningBody"),"reasoning toggle shown and collapsed when autoFold is enabled");
Check(!Get<Button>("ReasoningToggle").GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains('字')==true),"reasoning toggle omits character count");
Click("ReasoningToggle");
Check(Visible("ReasoningBody") && HasText("逐步推导"),"expanding reasoning toggle reveals thinking chain");
Click("ReasoningToggle");
Check(!Visible("ReasoningBody"),"collapsing reasoning toggle hides thinking chain");
var maxBtn=Get<Button>("MaximizeWindow");
Check(ToolTip.GetTip(maxBtn)?.ToString()=="最大化","normal state shows maximize caption button");
win.WindowState=WindowState.Maximized;Flush();
Check(ToolTip.GetTip(maxBtn)?.ToString()=="向下还原","maximized state switches to restore caption button");
win.WindowState=WindowState.Normal;Flush();
Click("RunDetails");Check(Visible("RunInfo"),"details toggle");Click("RunDetails");
Check(Get<Image>("FrogDone").Source!=null && !Visible("FrogImageSlot"),"completed request uses still portrait");
Check(HasText("今天"),"latest history group");
Check(Visible("VoiceInput") && Visible("SpeakAnswer"),"voice input and answer readout buttons visible");
Click("Mode");Check(Visible("AnswerMode3"),"practice quiz mode available");Click("AnswerMode1");Click("Mode");Click("AnswerMode0");
Check(Visible("ComposerTools") && !Visible("ForceWebSearchChip") && FakeHandler.SawWebSearchParam,"default autonomous web search enabled while composer stays uncluttered");
Check(win.GetVisualDescendants().Any(x=>x.Name=="Composer" && x.GetType().Name=="ContinuousCard"),"composer uses G2 continuous squircle corners");
Check(Visible("QuoteAnswer") && Visible("BookmarkMistake") && Visible("ExportAnswer"),"quote, bookmark-mistake and export buttons visible on answers");
Click("BookmarkMistake");
Click("MemoryCenter");
Check(Visible("MemoryCenterModal") && HasText("学习记忆与错题本"),"memory center modal opens and lists bookmarked mistake");
win.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape,Avalonia.Input.RawInputModifiers.None);Flush();
Click("ComposerTools");
Check(Visible("Import") && Visible("ForceWebSearch") && !Visible("DeepResearch") && Visible("OpenMcpSettings") && Visible("OpenWebSearchSettings"),"plus menu stays lean without manual deep research switch");
Click("ForceWebSearch");
Check(Visible("ForceWebSearchChip"),"enabling forced web search shows removable chip");
Check(Visible("ContextMeter"),"OpenCode-style session context meter visible in chat header");
Click("ContextMeter");
Check(Visible("CompactContextButton"),"context meter popover exposes /compact action");
win.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape,Avalonia.Input.RawInputModifiers.None);Flush();
Click("Settings");
Click("McpTab");
Check(Visible("AgentToolsEnabled") && Visible("McpRequireApproval") && Visible("McpName") && Visible("AddMcpServer"),"MCP, Agent tools and approval gate settings visible");
Click("WebSearchTab");
Check(Get<ToggleSwitch>("WebSearchEnabled").IsChecked==true && Visible("WsMode:Auto") && Visible("WsMode:Native") && Visible("WsMode:Local") && Visible("WsEngine:Bing") && Visible("SearxngUrl"),"web search settings tab defaults to enabled autonomous search");
Click("WsMode:Auto");Click("WsEngine:Bing");
Click("Apply");
Get<TextBox>("Question").Text="查一下今日科技";
Click("Send");
Until(()=>Visible("SourcesToggle"));
Check(!Visible("SourcesBody"),"sources card starts collapsed when autoFold is enabled");
{
    string TextOfBlock(TextBlock t) => !string.IsNullOrEmpty(t.Text) ? t.Text
        : string.Concat((t.Inlines ?? []).OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text));
    var srcToggle=Get<Button>("SourcesToggle");
    var techAns=win.GetVisualDescendants().OfType<TextBlock>().First(t=>t.IsEffectivelyVisible && TextOfBlock(t).Contains("已联网获取结果"));
    var srcY=srcToggle.TranslatePoint(new Point(),win)!.Value.Y;
    var ansY=techAns.TranslatePoint(new Point(),win)!.Value.Y;
    Check(srcY<ansY,"search/sources disclosure row renders strictly ABOVE the final answer (never below)");
}
Click("SourcesToggle");
Check(Visible("SourcesBody") && HasText("科技参考页面"),"expanding sources card displays citation links");
Get<TextBox>("Question").Text="多步验算积分";
Click("Send");
Until(()=>HasText("多步验算完成：20"));
{
    var toolRow=Get<Button>("ToolCallRow");
    var multiAns=win.GetVisualDescendants().OfType<TextBlock>().First(t=>t.IsEffectivelyVisible && t.Text?.Contains("多步验算完成：20")==true);
    Check(toolRow.TranslatePoint(new Point(),win)!.Value.Y < multiAns.TranslatePoint(new Point(),win)!.Value.Y,
        "multi-step tool call disclosure row renders in Process Region strictly ABOVE the final answer");
    Click("ToolCallRow");
    Check(HasText("运算") && HasText("积分") && HasText("结果") && HasText("20") && !HasText("\"ok\":true"),
        "expanding math_verify tool row displays parsed Chinese labels and result instead of raw JSON");
    Click("ToolCallRow");
}
Click("ForceWebSearchChip");
Check(!Visible("ForceWebSearchChip"),"clicking forced web search chip restores autonomous mode");
var chatMenu=win.GetVisualDescendants().OfType<Button>().Single(b=>b.Name?.StartsWith("ChatMenu:")==true);
Click(chatMenu.Name!);
Check(Visible("PinChat") && Visible("RenameChat") && Visible("DeleteChat"),"history actions");
Click("PinChat");
Check(HasText("置顶"),"pin from the history menu");
Click(chatMenu.Name!);Click("PinChat");
Check(HasText("今天"),"unpin from the history menu");
Click(chatMenu.Name!);Click("RenameChat");
var rename=win.GetVisualDescendants().OfType<TextBox>().First(t=>t.IsEffectivelyVisible && t.MaxLength==64);
rename.Text="改名测试";Flush();
win.GetVisualDescendants().OfType<Button>().First(b=>b.IsEffectivelyVisible && b.Content is TextBlock t && t.Text=="保存").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));Flush();
Check(new Taiye.Storage.History(dir).Load().Single().Title=="改名测试","rename persists");
Click(chatMenu.Name!);Click("DeleteChat");
Check(HasText("删除这段对话？"),"deletion requires confirmation");
win.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape,Avalonia.Input.RawInputModifiers.None);Flush();
Check(new Taiye.Storage.History(dir).Load().Count>=1,"cancelled deletion keeps the chat");
Check(File.Exists(Path.Combine(dir,"history.json")) && File.Exists(Path.Combine(dir,"preferences.json")) && !Directory.Exists(Path.Combine(dir,"Data")),"history and preferences directly in storage folder");
Check(!new Taiye.Storage.History(dir).Load().SelectMany(c=>c.Messages).Any(m=>m.Text.Contains("奶蛙")),"status is not persisted");
FakeHandler.Wait=true;
Get<TextBox>("Question").Text="继续";Click("Send");
Check(HasText("奶蛙深度思考中..."),"initial status");
Check(win.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text=="奶蛙深度思考中..." && t.Foreground is Avalonia.Media.LinearGradientBrush),"thinking status displays text shimmer");
var waiting=Get<Image>("FrogImageSlot");
var firstFrame=waiting.Source;
Until(()=>waiting.Source!=firstFrame);
Check(waiting.Source!=null,"frog animation advances while waiting");
Click("FoldChat");Click("OpenChat");
Until(()=>HasText("奶蛙智慧") && !HasText("奶蛙深度思考中..."),4000);
Check(Visible("Send"),"three second status switch across collapse");
Until(()=>HasText("奶蛙深度思考中..."),4000);
Click("Send");Until(()=>!HasText("奶蛙深度思考中..."));
Check(Get<TextBox>("Question").Text=="继续","cancellation restores draft");
Check(!Visible("FrogImageSlot"),"stopping removes the animation");
var attach = typeof(MainWindow).GetMethod("Attach", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
string ImageData(string file)
{
    using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://Taiye/Assets/"+file));
    using var bytes = new MemoryStream();
    stream.CopyTo(bytes);
    return "data:image/png;base64," + Convert.ToBase64String(bytes.ToArray());
}
var firstImage = ImageData("Mark.png");
var nextImage = ImageData("Logo.png");
attach.Invoke(win,[firstImage]);Flush();
var preview=Get<Button>("PreviewAttachment");
var remove=Get<Button>("RemoveAttachment");
var corner=remove.TranslatePoint(new Point(remove.Bounds.Width/2,remove.Bounds.Height/2),preview)!.Value;
Check(corner.X>preview.Bounds.Width-20 && corner.X<=preview.Bounds.Width && corner.Y is >=0 and <20,"remove button is anchored to the thumbnail");
Click("RemoveAttachment");
Check(!Visible("PreviewAttachment"),"remove clears the attachment");
attach.Invoke(win,[firstImage]);
Get<TextBox>("Question").Text="第一题";Click("Send");
attach.Invoke(win,[nextImage]);
Get<TextBox>("Question").Text="下一题";Click("Send");
Until(()=>Visible("SwitchDraft"));
Check(Get<TextBox>("Question").Text=="第一题","cancellation restores the original question separately");
Click("SwitchDraft");
Check(Get<TextBox>("Question").Text=="下一题","the new draft is still available");
Click("SwitchDraft");
FakeHandler.Wait=false;
Click("Send");
Until(()=>FakeHandler.LastImage==firstImage);
Check(FakeHandler.LastText=="第一题","resending pairs the original text with the original image");
Click("Send");
Until(()=>FakeHandler.LastImage==nextImage);
Check(FakeHandler.LastText=="下一题" && !Visible("SwitchDraft"),"the next draft keeps its own image");
Click("NewChat");
Check(Get<TextBox>("Question").Text is null or "", "new chat resets composer");
Check(!Directory.GetFiles(dir, "*",SearchOption.AllDirectories).Any(f=>File.ReadAllText(f).Contains("dummy-test-key")),"no key on disk");
Get<TextBox>("Question").Text="2+3";Click("Send");
Get<TextBox>("Question").Text="再讲一遍";Click("Send");
Check(win.GetVisualDescendants().OfType<Button>().Count(x=>x.Name=="RetryAnswer" && x.IsEffectivelyVisible)==1,"only last round can be retried");
Click("Settings"); Click("ModelTab");
Check(string.IsNullOrEmpty(Get<TextBox>("Secret").Text),"existing secret not prefilled");
Get<TextBox>("Endpoint").Text="http://another.invalid/v1";Click("Apply");
Check(Visible("Endpoint"),"reject insecure service address");
Get<TextBox>("Endpoint").Text="https://another.invalid/v1";Click("Apply");
Check(Visible("Secret"),"new service needs its own key");

Get<TextBox>("Endpoint").Text="https://another.invalid/v1";Get<TextBox>("Secret").Text="dummy-second";
Get<TextBox>("ModelId").Text="local-model";Click("Apply");
Click("Models");
Check(!Visible("ManualEffort") && !Visible("EffortSlider") && HasText("标准"),"unknown model uses standard label without slider");
win.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape,Avalonia.Input.RawInputModifiers.None);Flush();
Check(!Visible("RetryAnswer") && !HasText("答案是 5"),"changing services starts a new chat");
Click("Search");Get<TextBox>("Filter").Text="private query";
Click("Settings"); Click("DataTab");
Check(Visible("DataFolderInput") && Visible("BrowseDataFolder") && Visible("ApplyDataFolder") && Visible("OpenDataFolder") && Visible("ResetDataFolder"),"data folder location controls visible in Data tab");
var migratedDir = Path.Combine(dir, "moved-data");
Get<TextBox>("DataFolderInput").Text = migratedDir; Flush();
Click("ApplyDataFolder");
Check(File.Exists(Path.Combine(migratedDir, "preferences.json")) && Taiye.Storage.DataDirectory.LoadCustomPath(storageCfg) == Path.GetFullPath(migratedDir),
    "migrating data folder copies data live and persists custom location");
var remember=Get<ToggleSwitch>("Remember");remember.IsChecked=false;
void ByText(string title) { var b=win.GetVisualDescendants().OfType<Button>().First(e=>e.Content is TextBlock t && t.Text==title); b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));Flush(); }
ByText("清空记录");ByText("确认删除");
Check(!Visible("Filter") || string.IsNullOrEmpty(Get<TextBox>("Filter").Text),"clear also removes query");
Get<TextBox>("Question").Text="2+3";Click("Send");
Check(FakeHandler.Effort==null && FakeHandler.LastMessages==2,"optional effort omitted and no cross-service context");
Check(!File.Exists(Path.Combine(migratedDir,"history.json")),"disabling history before clearing is respected");
win.Close();
win=new MainWindow(null,new HttpClient(new FakeHandler()),false,configDir);
win.Show();Flush();
Get<TextBox>("Question").Text="第一次提问";
attach.Invoke(win,[firstImage]);Flush();
Click("Send");
Click("OpenAI");
Get<TextBox>("Secret").Text="sample-key";
Get<TextBox>("ModelId").Text="sample-model";
Click("Apply");
Check(Get<TextBox>("Question").Text=="第一次提问" && Visible("PreviewAttachment"),"first-time configuration preserves the draft");
win.Close();
win=new MainWindow(null,new HttpClient(new FakeHandler()),false,configDir);
win.Show();Flush();
if(!Visible("Settings")) Click("OpenHistory");
Click("Settings");Click("DataTab");
Check(!Get<ToggleSwitch>("Remember").IsEnabled && Get<ToggleSwitch>("Remember").IsChecked==false,"unavailable folder is memory-only");
win.Close();
using var bitmap = new SkiaSharp.SKBitmap(640, 220);
using var canvas = new SkiaSharp.SKCanvas(bitmap);
canvas.Clear(SkiaSharp.SKColors.White);
using var paint = new SkiaSharp.SKPaint { TextSize=72, Color=SkiaSharp.SKColors.Black, IsAntialias=true };
paint.Style=SkiaSharp.SKPaintStyle.Stroke;paint.StrokeWidth=7;paint.StrokeCap=SkiaSharp.SKStrokeCap.Round;
using var digits=SkiaSharp.SKPath.ParseSvgPathData("M45 86L66 65V148M48 148H84 M157 98A27 27 0 1 1 103 98A27 27 0 1 1 157 98Q158 140 115 152 M210 109H268 M239 80V138 M316 82Q331 56 356 76Q375 96 314 148H367 M390 75Q441 60 432 94Q428 106 410 106Q442 106 435 133Q430 154 389 146 M487 96H540 M487 124H540 M570 86Q577 61 602 73Q626 90 592 111V122 M592 143V144");
canvas.DrawPath(digits,paint);
using var png=bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png,100);
string photo=MainWindow.ImageData(new MemoryStream(png.ToArray()));
Check(photo.StartsWith("data:image/jpeg;base64,/9j/"),"photo prepared as JPEG");
File.WriteAllBytes(".test/synthetic.jpg",Convert.FromBase64String(photo.Split(',')[1]));
using var verify=SkiaSharp.SKBitmap.Decode(Convert.FromBase64String(photo.Split(',')[1]));
Check(verify.GetPixel(239,109).Red<30,"photo retained the black strokes");
if(args.Contains("--live-image"))
{
    var config=File.ReadAllLines("文本文件.txt");
    var liveModel=args.SkipWhile(arg=>arg!="--live-image").Skip(1).FirstOrDefault()
        ?? throw new ArgumentException("Specify the model ID after --live-image.");
    using var client = new HttpClient(new HttpClientHandler{AllowAutoRedirect=false});
    var solver = new Taiye.AI.Solver(client,config[0].Split(':',2)[1].Trim(),config[1].Split(':',2)[1].Trim());
    var result=Task.Run(async()=>
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(55));
        var answer="";
        await foreach(var token in solver.SolveAsync(liveModel,[new("user","解图中的题，只返回最终数字",photo)],cts.Token)) answer+=token;
        return answer;
    }).GetAwaiter().GetResult();
    Check(result.Contains("42"),"synthetic image solved");
}

class FakeHandler : HttpMessageHandler
{
    public static bool Sent, Wait, SawWebSearchParam;
    public static string? LastText, LastImage;
    public static string? Effort;
    public static int Count,LastMessages;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
    {
        if(req.Method==HttpMethod.Get) return new() {Content=new StringContent("""{"data":[{"id":"demo-vision","effort":{"supported_levels":["low","high","xhigh"],"default":"low"}},{"id":"demo-text","supported_parameters":["temperature"]},{"id":"demo-budget","thinking_budget":{"min":512,"max":4096,"step":512},"supported_reasoning_modes":["fast","standard"]}]}""")};
        if(Wait) await Task.Delay(Timeout.Infinite, ct);
        using var body=System.Text.Json.JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
        Count++;LastMessages=body.RootElement.GetProperty("messages").GetArrayLength();
        bool hasSearch=body.RootElement.TryGetProperty("web_search_options",out _) || body.RootElement.TryGetProperty("tools",out _) || body.RootElement.TryGetProperty("enable_search",out _);
        if(hasSearch) SawWebSearchParam=true;
        var content=body.RootElement.GetProperty("messages")[LastMessages-1].GetProperty("content");
        if(content.ValueKind==System.Text.Json.JsonValueKind.Array)
        {
            LastText=content[0].GetProperty("text").GetString();
            LastImage=content[1].GetProperty("image_url").GetProperty("url").GetString();
        }
        Effort=body.RootElement.TryGetProperty("reasoning_effort",out var level)?level.GetString():null;
        Sent = req.RequestUri?.Host=="example.invalid" && req.Headers.Authorization?.Parameter=="dummy-test-key" && System.Text.Json.JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct)).RootElement.GetProperty("messages")[1].GetProperty("content").GetString()=="2+3";
        bool isTechQuery=content.ValueKind==System.Text.Json.JsonValueKind.String && content.GetString()?.Contains("今日科技")==true;
        if(hasSearch && isTechQuery)
            return new() { Content=new StringContent("""{"choices":[{"message":{"content":"已联网获取结果 [1]，见 [科技参考页面](https://news.example/tech)。","annotations":[{"type":"url_citation","url_citation":{"url":"https://news.example/tech","title":"科技参考页面"}}]}}]}""",System.Text.Encoding.UTF8,"application/json") };
        bool isMultiStepQuery=content.ValueKind==System.Text.Json.JsonValueKind.String && content.GetString()?.Contains("多步验算积分")==true;
        if(isMultiStepQuery)
            return new() { Content=new StringContent("""{"choices":[{"message":{"reasoning_content":"先调用数学验算工具核对积分值。","tool_calls":[{"id":"ui_math_1","type":"function","function":{"name":"math_verify","arguments":"{\"operation\":\"integrate\",\"expression\":\"3*x^2-2*x+1\",\"variable\":\"x\",\"extra\":\"1,3\"}"}}]}}]}""",System.Text.Encoding.UTF8,"application/json") };
        var lastRole=body.RootElement.GetProperty("messages")[LastMessages-1].GetProperty("role").GetString();
        if(lastRole=="tool")
            return new() { Content=new StringContent("""{"choices":[{"message":{"reasoning_content":"工具返回结果 20，确认无误后输出最终结论。","content":"多步验算完成：20。"}}]}""",System.Text.Encoding.UTF8,"application/json") };
        return new() { Content=new StringContent("""{"choices":[{"message":{"reasoning_content":"逐步推导：2+3=5，并核对公式表示。","content":"答案是 5\n**结论：$$\\boxed{x^2}$$**\n$$\\int_0^2 x\\,dx=\\Big[\\frac{x^2}{2}\\Big]_0^2=\\frac{4}{2}-0=2$$\n验证 $x$\n```taiye-quiz\n{\"title\":\"自测\",\"questions\":[{\"id\":\"q1\",\"type\":\"single\",\"mode\":\"fixed\",\"prompt\":\"2+3=?\",\"options\":[\"4\",\"5\"],\"answer\":\"5\",\"explanation\":\"基础加法\"}]}\n```\n```taiye-flashcards\n{\"title\":\"闪卡\",\"cards\":[{\"front\":\"A\",\"back\":\"B\"}]}\n```\n```taiye-calc\n{\"title\":\"计算\",\"params\":[{\"name\":\"x\",\"label\":\"x\",\"min\":0,\"max\":10,\"step\":1,\"value\":2}],\"outputs\":[{\"label\":\"平方\",\"expr\":\"x^2\"}]}\n```"}}]}""",System.Text.Encoding.UTF8,"application/json") };
    }
}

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
var win = new MainWindow(dir, new HttpClient(new FakeHandler()), false,configDir);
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
Check(HasText("Power BY GPT6.3Astra") && HasText("Design by 云里是个太阳"),"attribution in settings");
Click("AboutTab");Check(Get<Image>("AboutLogo").Source!=null,"full logo on about page");
Click("ModelTab");
Check(Get<TextBlock>("EffortValue").Text=="高","default effort high");
void SetLevel(Avalonia.Input.Key key) { Get<Grid>("EffortSlider").RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent=Avalonia.Input.InputElement.KeyDownEvent,Key=key });Flush(); }
SetLevel(Avalonia.Input.Key.End);Check(Get<TextBlock>("EffortValue").Text=="极高","keyboard selects xhigh");
Check(Get<TextBox>("Endpoint").Text=="https://example.invalid/v1","preset address is loaded without manual entry");
Check(string.IsNullOrEmpty(Get<TextBox>("Secret").Text) && Get<TextBox>("Secret").Watermark!.Contains("已预设"),"preset is active without exposing token");
Click("Apply");
Get<TextBox>("Question").Text = "2+3";
Click("Send");
for (int i=0;i<120 && !FakeHandler.Sent;i++) {Thread.Sleep(10);Flush();}
Flush();
Check(FakeHandler.Sent,"submitted via configured client");
Check(FakeHandler.Effort=="xhigh","selected effort reaches server");
Click("RetryAnswer");
Check(FakeHandler.Count==2 && FakeHandler.LastMessages==2,"retry replaces last answer and avoids duplicate context");
Check(win.GetVisualDescendants().OfType<TextBlock>().Any(x=>x.Text?.Contains("答案是 5")==true),"answer displayed");
Check(win.GetVisualDescendants().OfType<Image>().Any(x=>x.Name==null && x.Source!=null && x.IsEffectivelyVisible),"math is typeset");
Check(!win.GetVisualDescendants().OfType<TextBlock>().Any(t=>t.Text?.Contains("**")==true),"bold around display math does not leave raw markup");
Check(!HasText("boxed"),"boxed LaTeX renders without raw markup");
Check(HasText("奶蛙智慧 · 用时") && !Visible("RunInfo"),"finished status collapses");
Click("RunDetails");Check(Visible("RunInfo"),"details toggle");Click("RunDetails");
Check(Get<Image>("FrogDone").Source!=null && !Visible("FrogImageSlot"),"completed request uses still portrait");
Check(HasText("今天"),"latest history group");
Check(File.Exists(Path.Combine(dir,"history.json")) && File.Exists(Path.Combine(dir,"preferences.json")) && !Directory.Exists(Path.Combine(dir,"Data")),"history and preferences directly in storage folder");
Check(!new Taiye.Storage.History(dir).Load().SelectMany(c=>c.Messages).Any(m=>m.Text.Contains("奶蛙")),"status is not persisted");
FakeHandler.Wait=true;
Get<TextBox>("Question").Text="继续";Click("Send");
Check(HasText("奶蛙深度思考中..."),"initial status");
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
Get<ToggleSwitch>("SendEffort").IsChecked=false;
Get<TextBox>("Endpoint").Text="https://another.invalid/v1";Get<TextBox>("Secret").Text="dummy-second";Click("Apply");
Check(!Visible("RetryAnswer") && !HasText("答案是 5"),"changing services starts a new chat");
Click("Search");Get<TextBox>("Filter").Text="private query";
Click("Settings"); Click("DataTab");
var remember=Get<ToggleSwitch>("Remember");remember.IsChecked=false;
void ByText(string title) { var b=win.GetVisualDescendants().OfType<Button>().First(e=>e.Content is TextBlock t && t.Text==title); b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));Flush(); }
ByText("清空记录");ByText("确认删除");
Check(!Visible("Filter") || string.IsNullOrEmpty(Get<TextBox>("Filter").Text),"clear also removes query");
Get<TextBox>("Question").Text="2+3";Click("Send");
Check(FakeHandler.Effort==null && FakeHandler.LastMessages==2,"optional effort omitted and no cross-service context");
Check(!File.Exists(Path.Combine(dir,"history.json")),"disabling history before clearing is respected");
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
    using var client = new HttpClient(new HttpClientHandler{AllowAutoRedirect=false});
    var solver = new Taiye.AI.Solver(client,config[0].Split(':',2)[1].Trim(),config[1].Split(':',2)[1].Trim());
    var result=Task.Run(async()=>
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(55));
        var answer="";
        await foreach(var token in solver.SolveAsync("gpt-6-astra",[new("user","解图中的题，只返回最终数字",photo)],cts.Token)) answer+=token;
        return answer;
    }).GetAwaiter().GetResult();
    Check(result.Contains("42"),"synthetic image solved by gpt-6-astra");
}

class FakeHandler : HttpMessageHandler
{
    public static bool Sent, Wait;
    public static string? LastText, LastImage;
    public static string? Effort;
    public static int Count,LastMessages;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct)
    {
        if(req.Method==HttpMethod.Get) return new() {Content=new StringContent("""{"data":[]}""")};
        if(Wait) await Task.Delay(Timeout.Infinite, ct);
        using var body=System.Text.Json.JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct));
        Count++;LastMessages=body.RootElement.GetProperty("messages").GetArrayLength();
        var content=body.RootElement.GetProperty("messages")[LastMessages-1].GetProperty("content");
        if(content.ValueKind==System.Text.Json.JsonValueKind.Array)
        {
            LastText=content[0].GetProperty("text").GetString();
            LastImage=content[1].GetProperty("image_url").GetProperty("url").GetString();
        }
        Effort=body.RootElement.TryGetProperty("reasoning_effort",out var level)?level.GetString():null;
        Sent = req.RequestUri?.Host=="example.invalid" && req.Headers.Authorization?.Parameter=="dummy-test-key" && System.Text.Json.JsonDocument.Parse(await req.Content!.ReadAsStringAsync(ct)).RootElement.GetProperty("messages")[1].GetProperty("content").GetString()=="2+3";
        return new() { Content=new StringContent("""{"choices":[{"message":{"content":"答案是 5\n**结论：$$\\boxed{x^2}$$**\n验证 $x$"}}]}""",System.Text.Encoding.UTF8,"application/json") };
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Taiye.AI;
using Taiye.Desktop;

AppBuilder.Configure<Application>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
var window=new Window { Width=286, Height=46 };
var choices=new ReasoningProfile { Levels=[new("a","A"),new("b","B"),new("c","C")] };
var changes=new List<ReasoningSelection>();
var preview=new ReasoningSelection();
var track=new EffortTrack(choices,new("a"),(v,_)=>preview=v,changes.Add);
window.Content=track;
window.Show();
Dispatcher.UIThread.RunJobs();
void Check(bool ok,string name)
{
    if(!ok) throw new Exception(name);
    Console.WriteLine("PASS "+name);
}
void WaitForSnap()
{
    using var timer=new CancellationTokenSource(520);
    Dispatcher.UIThread.MainLoop(timer.Token);
    Check(!track.IsSettling,"finite snap animation");
}
void Pump(int ms)
{
    using var timer=new CancellationTokenSource(ms);
    Dispatcher.UIThread.MainLoop(timer.Token);
}
Check(MotionSpringEasing.Instance.Ease(0)==0 && MotionSpringEasing.Instance.Ease(1)==1 && MotionSpringEasing.Instance.Ease(0.56)>1,"Motion spring curve includes physical overshoot and exact endpoints");
window.MouseDown(new Point(15,22),MouseButton.Left);
for(int x=16;x<=226;x++)
{
    window.MouseMove(new Point(x,22),RawInputModifiers.LeftMouseButton);
    if(Math.Abs(track.Position-(x-15d)/256)>0.0001 || changes.Count!=0)
        throw new Exception("drag jumped or committed while pressed");
}
Check(track.IsDragging && preview.Level=="c" && track.Intensity>0 && track.IsStardustRunning,"continuous drag and high state preview with stardust");
window.MouseUp(new Point(226,22),MouseButton.Left);
Check(changes.Single().Level=="c" && track.IsSettling && track.Position<1,"one commit, smooth snap starts at pointer");
WaitForSnap();
Check(track.Position==1 && track.Intensity==1 && track.IsStardustRunning,"high state settles while stardust continues");
int frameBefore=track.StardustFrame;
Pump(180);
Check(track.IsStardustRunning && track.StardustFrame!=frameBefore,"stardust advances continuously in high state");
window.MouseDown(new Point(124,21),MouseButton.Left);
window.MouseUp(new Point(124,21),MouseButton.Left);
WaitForSnap();
Check(changes.Last().Level=="b" && track.Position==.5 && !track.IsStardustRunning,"track click settles to nearest choice and stops stardust");
int idleFrame=track.StardustFrame;
Pump(150);
Check(!track.IsStardustRunning && track.StardustFrame==idleFrame,"no stardust frames advance at low intensity");
foreach(var key in new[]{PhysicalKey.ArrowRight,PhysicalKey.ArrowLeft,PhysicalKey.Home,PhysicalKey.End})
{
    window.KeyPressQwerty(key,RawInputModifiers.None);
    window.KeyReleaseQwerty(key,RawInputModifiers.None);
}
Check(changes.Select(v=>v.Level).SequenceEqual(["c","b","c","b","a","c"]),"keyboard navigation");
WaitForSnap();
Check(track.IsStardustRunning,"keyboard End activates high state stardust");
track.Reset(new());
WaitForSnap();
Check(changes.Count==6 && preview.IsDefault && !track.IsStardustRunning,"reset to service default stops stardust");
window.KeyPressQwerty(PhysicalKey.End,RawInputModifiers.None);
window.KeyReleaseQwerty(PhysicalKey.End,RawInputModifiers.None);
Pump(100);
Check(track.IsStardustRunning,"high state active before detach");
var detachedTrack=track;
window.Content=null;
Dispatcher.UIThread.RunJobs();
Check(!detachedTrack.IsSettling && !detachedTrack.IsStardustRunning,"detaching from visual tree stops snap and stardust immediately");
int detachedFrame=detachedTrack.StardustFrame;
Pump(150);
Check(!detachedTrack.IsStardustRunning && detachedTrack.StardustFrame==detachedFrame,"zero residual frames after detach");
var budget = new ReasoningProfile {Budget=new(100,1100,10,500,"thinking_budget")};
track=new EffortTrack(budget,new(),(v,_)=>preview=v,changes.Add);
window.Content=track;
Dispatcher.UIThread.RunJobs();
window.MouseDown(new Point(84,21),MouseButton.Left);
window.MouseMove(new Point(155,21),RawInputModifiers.LeftMouseButton);
window.MouseUp(new Point(155,21),MouseButton.Left);
Check(changes.Last().Budget==650,"budget respects min, max and step");
var touch = new Pointer(23,PointerType.Touch,true);
var contact=new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
track.RaiseEvent(new PointerPressedEventArgs(track,touch,track,new Point(15,23),1,contact,KeyModifiers.None,1));
track.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,track,touch,track,new Point(99,23),2,contact,KeyModifiers.None));
Check(track.IsDragging && Math.Abs(track.Position-84/256d)<.001,"touch follows the contact");
track.RaiseEvent(new PointerReleasedEventArgs(track,touch,track,new Point(99,23),3,new PointerPointProperties(),KeyModifiers.None,MouseButton.Left));
Check(!track.IsDragging && changes.Last().Budget==430,"touch release commits one budget");
foreach(var dark in new[]{false,true})
foreach(var seed in new[]{"#000000","#FFFFFF","#73F8E2","#B71BD0","#F0DC1C","#08796B"})
{
    Palette.Apply(new Appearance(dark,Avalonia.Media.Color.Parse(seed)));
    if(Palette.Contrast(Palette.Accent.Color,Palette.Selected.Color)<4.5 ||
        Palette.Contrast(Palette.Action.Color,Palette.OnAction.Color)<4.5 ||
        Palette.Contrast(Palette.Focus.Color,Palette.Surface.Color)<3)
        throw new Exception("theme contrast "+seed);
}
Check(true,"light and dark contrast");
Palette.Apply(new Appearance(false,Avalonia.Media.Color.Parse("#226DD6")));
Check(Palette.TrackEnd.Color.B>Palette.TrackEnd.Color.G &&
    Palette.Disabled.Color.B>=Palette.Disabled.Color.G &&
    Palette.CameraGradient.GradientStops[0].Color.B>Palette.CameraGradient.GradientStops[0].Color.G,
    "blue theme eliminates stray green hues across track, disabled controls and camera");
window.Close();

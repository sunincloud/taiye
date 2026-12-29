using System.Diagnostics;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

// The indicator belongs to a single request, never to the conversation transcript.
internal sealed class ResponseStatus : IDisposable
{
    private readonly Stopwatch clock=Stopwatch.StartNew();
    private readonly DispatcherTimer timer=new() {Interval=TimeSpan.FromMilliseconds(50)};
    private readonly Image avatar=AppArt.Picture("FrogImageSlot",AppArt.Waiting(0),42);
    private bool writing;
    private static readonly IBrush Gold=Brush("#AC7400");
    private readonly TextBlock caption=Label("奶蛙深度思考中...",14,Gold,FontWeight.SemiBold);
    private readonly Border[] dots=new Border[3];
    private readonly StackPanel row;
    private int phase;
    public Control View=>row;

    public ResponseStatus()
    {
        var avatarSlot=new Border {CornerRadius=new(12),ClipToBounds=true,Child=avatar};
        var pulse=Row(4);
        for(int i=0;i<dots.Length;i++)
        {
            dots[i]=Card(null,2,Brush("#DDA71F"));
            dots[i].Width=dots[i].Height=4;pulse.Children.Add(dots[i]);
        }
        row=Row(9,avatarSlot,caption,pulse);row.Name="FrogStatus";
        timer.Tick+=Tick;timer.Start();
    }

    public void BeginWriting()
    {
        writing=true;
        avatar.Source=AppArt.Writing;
    }

    private void Tick(object? sender,EventArgs args)
    {
        if(!writing) avatar.Source=AppArt.Waiting(clock.ElapsedMilliseconds);
        double seconds=clock.Elapsed.TotalSeconds;
        int next=(int)(seconds/3)%2;
        if(phase!=next)
        {
            phase=next;
            caption.Text=phase==0?"奶蛙深度思考中...":"奶蛙智慧";
        }
        var t=seconds%3;
        caption.Opacity=.12+.88*Math.Min(1,Math.Min(t,3-t)/.21);
        for(int i=0;i<dots.Length;i++)
            dots[i].Opacity=.56+.44*Math.Sin(seconds*5-i*1.4);
    }

    public Control Finish(string model,string level,bool autoFold)
    {
        Dispose();
        var info=Label($"{model}   ·   {level}",13,Muted);
        var detail=Card(info,8,Brush("#F7F8FA"));
        detail.Name="RunInfo";detail.Padding=new(12,8);detail.IsVisible=!autoFold;
        var icon=Icon("down",14,Muted);
        void Update()=>icon.RenderTransform=new RotateTransform(detail.IsVisible?180:0);
        Update();
        var title=Label($"奶蛙智慧 · 用时 {(int)clock.Elapsed.TotalSeconds} 秒",13,Gold,FontWeight.Medium);
        var portrait=new Border {CornerRadius=new(10),ClipToBounds=true,Child=AppArt.Picture("FrogDone",AppArt.Done,34)};
        var button=ButtonOf(Row(8,portrait,title,icon),()=>{detail.IsVisible=!detail.IsVisible;Update();},"查看本次请求信息","RunDetails");
        button.Padding=new(2,4);
        return Col(4,button,detail);
    }

    public void Dispose()
    {
        timer.Stop();timer.Tick-=Tick;clock.Stop();
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;

namespace Taiye.Desktop;

public sealed partial class MainWindow : Window
{
    public static void Main()
    {
        AppBuilder.Configure<Application>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
        var win=new MainWindow { Width=286, Height=60 };
        var values=new List<int>();
        var slider=win.EffortSlider(2,values.Add);
        win.Content=slider; win.Show();
        Dispatcher.UIThread.RunJobs();
        if (slider.Bounds.Width!=286 || values.Count!=0) throw new Exception("Unexpected initial slider layout or event");
        win.MouseDown(new Point(10,18),MouseButton.Left);
        win.MouseMove(new Point(105,18),RawInputModifiers.LeftMouseButton);
        win.MouseMove(new Point(278,18),RawInputModifiers.LeftMouseButton);
        win.MouseUp(new Point(278,18),MouseButton.Left);
        foreach (var key in new[] { PhysicalKey.ArrowRight, PhysicalKey.ArrowLeft, PhysicalKey.Home, PhysicalKey.End })
        {
            win.KeyPressQwerty(key,RawInputModifiers.None);
            win.KeyReleaseQwerty(key,RawInputModifiers.None);
        }
        Dispatcher.UIThread.RunJobs();
        if (!values.SequenceEqual([0,1,3,2,0,3])) throw new Exception("Unexpected levels: "+string.Join(",",values));
        Console.WriteLine("PASS slider: click, drag, bounds, focus and keyboard");
        win.Close();
    }
}

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

public sealed partial class MainWindow
{
    private Control EffortSlider(int initial, Action<int> changed)
    {
        string[] levels = ["低", "中", "高", "极高"];
        int value = Math.Clamp(initial, 0, 3);
        var slider = new Grid
        {
            Name="EffortSlider", MinWidth=260, MaxWidth=420, Height=60, Focusable=true,
            Background=Brushes.Transparent, Cursor=new Cursor(StandardCursorType.Hand)
        };
        var gradient = new LinearGradientBrush
        {
            StartPoint=new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint=new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops={new GradientStop(Color.Parse("#366BF4"), 0), new GradientStop(Color.Parse("#14C9CD"), 1)}
        };
        const double inset = 18;
        var rail = Card(null, 4, gradient);
        rail.Height=8; rail.Margin=new(inset, 13, inset, 0); rail.VerticalAlignment=VerticalAlignment.Top;
        slider.Children.Add(rail);
        var canvas = new Canvas();
        slider.Children.Add(canvas);
        var labels = levels.Select(s=>Label(s, 13).Center()).ToArray();
        foreach (var label in labels)
        {
            label.Width=36; label.TextAlignment=TextAlignment.Center;
            Canvas.SetTop(label, 35); canvas.Children.Add(label);
        }
        var thumb = Card(null, 12, White, "0 2 7 0 #41044688");
        thumb.Width=thumb.Height=24; thumb.BorderBrush=Brush("#D8E7F6"); thumb.BorderThickness=new(1);
        Canvas.SetTop(thumb, 5); canvas.Children.Add(thumb);

        double Step() => Math.Max(1, (slider.Bounds.Width - inset*2)/3);
        void Update()
        {
            for (int i=0; i<labels.Length; i++)
            {
                Canvas.SetLeft(labels[i], i*Step());
                labels[i].Foreground = i==value ? Blue : Muted;
                labels[i].FontWeight = i==value ? FontWeight.SemiBold : FontWeight.Normal;
            }
            Canvas.SetLeft(thumb, inset + value*Step() - thumb.Width/2);
            AutomationProperties.SetName(slider, "思考强度：" + levels[value]);
        }
        void Select(int next)
        {
            next=Math.Clamp(next, 0, 3);
            if (value==next) return;
            value=next; Update(); changed(next);
        }
        void Seek(PointerEventArgs e) => Select((int)Math.Round((e.GetPosition(slider).X-inset)/Step()));
        slider.SizeChanged+=(_,_)=>Update();
        slider.GotFocus+=(_,_)=>thumb.BorderBrush=Blue;
        slider.LostFocus+=(_,_)=>thumb.BorderBrush=Brush("#D8E7F6");
        slider.PointerPressed+=(_,e)=>
        {
            if (!e.GetCurrentPoint(slider).Properties.IsLeftButtonPressed) return;
            slider.Focus(); e.Pointer.Capture(slider); Seek(e); e.Handled=true;
        };
        slider.PointerMoved+=(_,e)=>
        {
            if (e.Pointer.Captured==slider) Seek(e);
        };
        slider.PointerReleased+=(_,e)=>
        {
            if (e.Pointer.Captured!=slider) return;
            e.Pointer.Capture(null); Seek(e); e.Handled=true;
        };
        slider.KeyDown+=(_,e)=>
        {
            switch (e.Key)
            {
                case Key.Left: case Key.Down: Select(value-1); break;
                case Key.Right: case Key.Up: Select(value+1); break;
                case Key.Home: Select(0); break;
                case Key.End: Select(3); break;
                default: return;
            }
            e.Handled=true;
        };
        Update();
        return slider;
    }
}

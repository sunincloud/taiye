using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

// Interactive 2D Saturation-Value square + Hue rainbow bar for smooth live accent picking.
internal sealed class AccentColorPicker : StackPanel
{
    private double hue;
    private double sat;
    private double val;
    private readonly SvCanvas sv;
    private readonly HueBar hueBar;
    private readonly Action<Color> onPick;

    internal AccentColorPicker(Color initial, Action<Color> onPick)
    {
        this.onPick = onPick;
        Name = "AccentColorPicker";
        Spacing = 10;
        sv = new SvCanvas(this);
        hueBar = new HueBar(this);
        Children.Add(sv);
        Children.Add(hueBar);
        SetColor(initial);
    }

    internal void SetColor(Color color)
    {
        RgbToHsv(color, out double h, out double s, out double v);
        if (s > 0.001) hue = h;
        sat = s;
        val = v;
        sv.InvalidateVisual();
        hueBar.InvalidateVisual();
    }

    private void Notify()
    {
        sv.InvalidateVisual();
        hueBar.InvalidateVisual();
        onPick(HsvToRgb(hue, sat, val));
    }

    internal static void RgbToHsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255d, g = c.G / 255d, b = c.B / 255d;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        v = max;
        s = max <= 0 ? 0 : delta / max;
        if (delta <= 0) { h = 0; return; }
        double raw = max == r ? (g - b) / delta % 6 : max == g ? (b - r) / delta + 2 : (r - g) / delta + 4;
        h = raw * 60;
        if (h < 0) h += 360;
    }

    internal static Color HsvToRgb(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        s = Math.Clamp(s, 0, 1);
        v = Math.Clamp(v, 0, 1);
        double c = v * s;
        double x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        double m = v - c;
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0d),
            < 120 => (x, c, 0d),
            < 180 => (0d, c, x),
            < 240 => (0d, x, c),
            < 300 => (x, 0d, c),
            _ => (c, 0d, x)
        };
        return Color.FromRgb(
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }

    private sealed class SvCanvas : Control
    {
        private readonly AccentColorPicker owner;
        private IPointer? pointer;
        private readonly LinearGradientBrush hueGrad = new()
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Colors.Red, 1) }
        };
        private static readonly LinearGradientBrush ValueMask = new()
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Black, 1) }
        };

        internal SvCanvas(AccentColorPicker owner)
        {
            this.owner = owner;
            Name = "ColorSpectrum";
            Height = 92;
            Cursor = new Cursor(StandardCursorType.Cross);
        }

        private void Pick(PointerEventArgs e)
        {
            if (Bounds.Width <= 0 || Bounds.Height <= 0) return;
            var p = e.GetPosition(this);
            owner.sat = Math.Clamp(p.X / Bounds.Width, 0, 1);
            owner.val = Math.Clamp(1 - p.Y / Bounds.Height, 0, 1);
            owner.Notify();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            pointer = e.Pointer;
            pointer.Capture(this);
            Pick(e);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            if (pointer != e.Pointer) return;
            Pick(e);
            e.Handled = true;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (pointer != e.Pointer) return;
            Pick(e);
            pointer = null;
            e.Pointer.Capture(null);
            e.Handled = true;
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => pointer = null;

        public override void Render(DrawingContext context)
        {
            var rect = new Rect(Bounds.Size);
            if (rect.Width <= 0 || rect.Height <= 0) return;
            hueGrad.GradientStops[1].Color = HsvToRgb(owner.hue, 1, 1);
            using (context.PushClip(new RoundedRect(rect, Space.RadiusSm, Space.RadiusSm)))
            {
                context.DrawRectangle(hueGrad, null, rect);
                context.DrawRectangle(ValueMask, null, rect);
            }
            context.DrawRectangle(null, new Pen(Palette.Line, 1), rect, Space.RadiusSm, Space.RadiusSm);

            double x = Math.Clamp(owner.sat * rect.Width, 7, rect.Width - 7);
            double y = Math.Clamp((1 - owner.val) * rect.Height, 7, rect.Height - 7);
            var center = new Point(x, y);
            context.DrawEllipse(new SolidColorBrush(HsvToRgb(owner.hue, owner.sat, owner.val)),
                new Pen(Brushes.White, 2.5), center, 7, 7);
            context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.Parse("#66000000")), 1), center, 8.5, 8.5);
        }
    }

    private sealed class HueBar : Control
    {
        private readonly AccentColorPicker owner;
        private IPointer? pointer;
        private static readonly LinearGradientBrush Spectrum = new()
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.Parse("#FF0000"), 0.00),
                new GradientStop(Color.Parse("#FFFF00"), 1.0 / 6),
                new GradientStop(Color.Parse("#00FF00"), 2.0 / 6),
                new GradientStop(Color.Parse("#00FFFF"), 3.0 / 6),
                new GradientStop(Color.Parse("#0000FF"), 4.0 / 6),
                new GradientStop(Color.Parse("#FF00FF"), 5.0 / 6),
                new GradientStop(Color.Parse("#FF0000"), 1.00)
            }
        };

        internal HueBar(AccentColorPicker owner)
        {
            this.owner = owner;
            Name = "HueSlider";
            Height = 20;
            Cursor = new Cursor(StandardCursorType.Hand);
        }

        private void Pick(PointerEventArgs e)
        {
            double avail = Math.Max(1, Bounds.Width - 16);
            double frac = Math.Clamp((e.GetPosition(this).X - 8) / avail, 0, 1);
            owner.hue = frac * 359.9;
            owner.Notify();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            pointer = e.Pointer;
            pointer.Capture(this);
            Pick(e);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            if (pointer != e.Pointer) return;
            Pick(e);
            e.Handled = true;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            if (pointer != e.Pointer) return;
            Pick(e);
            pointer = null;
            e.Pointer.Capture(null);
            e.Handled = true;
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => pointer = null;

        public override void Render(DrawingContext context)
        {
            var width = Bounds.Width;
            if (width <= 16) return;
            var bar = new Rect(0, (Bounds.Height - 12) / 2, width, 12);
            context.DrawRectangle(Spectrum, new Pen(Palette.Line, 1), bar, 6, 6);
            double x = 8 + Math.Clamp(owner.hue / 360d, 0, 1) * (width - 16);
            var center = new Point(x, Bounds.Height / 2);
            context.DrawEllipse(new SolidColorBrush(HsvToRgb(owner.hue, 1, 1)), new Pen(Brushes.White, 2.5), center, 7.5, 7.5);
            context.DrawEllipse(null, new Pen(new SolidColorBrush(Color.Parse("#55000000")), 1), center, 9, 9);
        }
    }
}

public sealed partial class MainWindow
{
    private static Control AppearancePage()
    {
        Button light = null!, dark = null!;
        TextBox field = null!;
        AccentColorPicker picker = null!;
        var swatches = new List<(Button Button, Color Color)>();
        bool updating = false;
        light = ButtonOf(Label("浅色"), () => Update(Palette.Current with { Dark = false }), "浅色", "LightTheme");
        dark = ButtonOf(Label("深色"), () => Update(Palette.Current with { Dark = true }), "深色", "DarkTheme");
        var modes = Cells("*,*", "Auto", (light, 0, 0), (dark, 1, 0));
        foreach (var button in new[] { light, dark })
        {
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Margin = new(3);
            button.Height = Space.ControlHeight;
        }
        field = new TextBox { Name = "AccentColor", Watermark = "#RRGGBB", CornerRadius = new(Space.RadiusSm), MinHeight = Space.ControlHeight, MaxLength = 7 };
        AutomationProperties.SetName(field, "自定义强调色");
        var samples = Row(Space.Sm);
        samples.Margin = new(-5, 0, 0, 0);
        var colors = new[] { Appearance.Default.Accent, Color.Parse("#226DD6"), Color.Parse("#8450C4"),
            Color.Parse("#B5477B"), Color.Parse("#BB5622"), Color.Parse("#526275") };
        foreach (var color in colors)
        {
            var sample = ButtonOf(new Border { Width = 28, Height = 28, CornerRadius = new(14), Background = new SolidColorBrush(color) },
                () => Update(Palette.Current with { Accent = color }), color.ToString(), "Accent" + swatches.Count);
            sample.Width = sample.Height = 40;
            sample.Padding = new(4);
            sample.CornerRadius = new(20);
            sample.BorderThickness = new(2);
            samples.Children.Add(sample);
            swatches.Add((sample, color));
        }
        var reset = ButtonOf(Row(6, Icon("retry", 15, Accent), Label("恢复默认", 13, Accent)),
            () => Update(Appearance.Default), "恢复默认外观", "ResetTheme");
        reset.Background = Selected;
        reset.Height = Space.ControlHeight;
        reset.Padding = new(Space.Md + 2, 0);
        reset.Margin = new(Space.Sm, 0, 0, 0);
        var preview = Card(Row(Space.Sm, Icon("check", 16, Accent), Label("选中项", 14, Accent)), Space.RadiusMd, Selected);
        preview.Height = Space.ControlHeight;
        preview.Padding = new(Space.Lg - 2, 0);
        var primary = Card(Label("主按钮", 14, Palette.OnAction), Space.RadiusMd, Palette.Action);
        primary.Height = Space.ControlHeight;
        primary.Padding = new(Space.Lg, 0);
        picker = new AccentColorPicker(Palette.Current.Accent, color => Update(Palette.Current with { Accent = color }, syncPicker: false));

        void Update(Appearance appearance, bool syncText = true, bool syncPicker = true)
        {
            Palette.Apply(appearance);
            light.Background = appearance.Dark ? Subtle : Surface;
            dark.Background = appearance.Dark ? Surface : Subtle;
            ((TextBlock)light.Content!).Foreground = appearance.Dark ? Muted : Accent;
            ((TextBlock)dark.Content!).Foreground = appearance.Dark ? Accent : Muted;
            foreach (var (button, color) in swatches)
                button.BorderBrush = color == appearance.Accent ? Palette.Focus : Brushes.Transparent;
            if (syncPicker) picker.SetColor(appearance.Accent);
            if (!syncText) return;
            updating = true;
            field.Text = $"#{appearance.Accent.R:X2}{appearance.Accent.G:X2}{appearance.Accent.B:X2}";
            field.BorderBrush = Line;
            updating = false;
        }
        field.TextChanged += (_, _) =>
        {
            if (updating) return;
            var input = field.Text?.Trim() ?? "";
            if (input.Length == 7 && input[0] == '#' && Color.TryParse(input, out var color))
            {
                field.BorderBrush = Line;
                Update(Palette.Current with { Accent = color }, syncText: false, syncPicker: true);
            }
            else field.BorderBrush = Palette.Danger;
        };
        field.LostFocus += (_, _) => Update(Palette.Current);
        Update(Palette.Current);
        return Col(Space.Md,
            Col(6, Label("显示模式", 14, Ink, FontWeight.Medium), Card(modes, Space.RadiusMd, Subtle)),
            Col(Space.Sm, Label("强调色", 14, Ink, FontWeight.Medium), samples, picker,
                Cells("*,Auto", "Auto", (field, 0, 0), (reset, 1, 0))),
            new Border { Height = 1, Background = Line },
            Row(Space.Md, primary, preview));
    }
}

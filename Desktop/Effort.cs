using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Taiye.AI;

namespace Taiye.Desktop;

// Easing curve sampled directly from Motion (motion@15.0.3, MIT License) spring(0.19, 0.14),
// matching Motion's official piecewise-linear cross-engine export (400ms duration).
internal sealed class MotionSpringEasing : Easing
{
    internal const int DurationMs = 400;
    internal static readonly MotionSpringEasing Instance = new();

    private static readonly double[] Samples =
    [
        0, 0.02312, 0.08106, 0.15996, 0.24956, 0.34247, 0.43358, 0.51953,
        0.59828, 0.66876, 0.7306, 0.78395, 0.82927, 0.8672, 0.89852, 0.92402,
        0.94449, 0.96069, 0.97331, 0.98297, 0.99022, 0.99552, 0.99929, 1.00186,
        1.00351, 1.00447, 1.00492, 1.00501, 1.00486, 1.00454, 1.00413, 1.00368,
        1.00321, 1.00276, 1.00233, 1.00195, 1.0016, 1.0013, 1.00104, 1.00082,
        1.00063, 1.00048, 1.00036, 1.00026, 1, 1, 1, 1, 1
    ];

    public override double Ease(double progress)
    {
        if (progress <= 0) return 0;
        if (progress >= 1) return 1;
        double scaled = progress * (Samples.Length - 1);
        int index = (int)scaled;
        if (index >= Samples.Length - 1) return Samples[^1];
        double frac = scaled - index;
        return Samples[index] + (Samples[index + 1] - Samples[index]) * frac;
    }
}

// Pointer position is continuous. Only the preview label and the final request use the model's scale.
// High-intensity stardust frames are captured directly from Magic UI Particles (MIT License)
// and packed as a 72-frame 2x HiDPI transparent seamless loop (Assets/StardustAtlas.png).
// Snap transitions execute through Avalonia's Animation engine with Motion's official spring curve.
internal sealed class EffortTrack : Control
{
    private const double Inset = 15;
    private const int AtlasCols = 3;
    private const int AtlasFrameCount = 72;
    private const int AtlasFrameWidth = 552;
    private const int AtlasFrameHeight = 48;
    private const double AtlasLogicalWidth = 276;
    private const int AtlasFps = 30;
    private const double StardustThreshold = 0.01;

    private static readonly StyledProperty<double> SnapProgressProperty =
        AvaloniaProperty.Register<EffortTrack, double>(nameof(SnapProgress));

    private static readonly Animation SnapAnimation = new()
    {
        Duration = TimeSpan.FromMilliseconds(MotionSpringEasing.DurationMs),
        Easing = MotionSpringEasing.Instance,
        FillMode = FillMode.Forward,
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(SnapProgressProperty, 0d) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(SnapProgressProperty, 1d) } }
        }
    };

    private static readonly Lazy<Bitmap?> StardustAtlas = new(() =>
    {
        using var stream = typeof(EffortTrack).Assembly.GetManifestResourceStream("Taiye.Assets.StardustAtlas.png");
        return stream == null ? null : new Bitmap(stream);
    });

    private readonly ReasoningProfile profile;
    private readonly Action<ReasoningSelection, bool> preview;
    private readonly Action<ReasoningSelection> commit;
    private readonly int last;
    private readonly DispatcherTimer stardustTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch stardustClock = new();
    private CancellationTokenSource? snapCts;
    private ReasoningSelection selected;
    private IPointer? pointer;
    private double from, target, intensity, startIntensity, targetIntensity;
    private bool hasMarker, isSettling, isAttached, effectsStopped;
    private int stardustFrame;
    private readonly LinearGradientBrush fill = new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops = { new GradientStop(), new GradientStop { Offset = 1 } }
    };

    private double SnapProgress
    {
        get => GetValue(SnapProgressProperty);
        set => SetValue(SnapProgressProperty, value);
    }

    internal double Position { get; private set; }
    internal bool IsSettling => isSettling;
    internal bool IsStardustRunning => stardustTimer.IsEnabled;
    internal int StardustFrame => stardustFrame;
    internal bool IsDragging => pointer != null;
    internal double Intensity => intensity;

    static EffortTrack()
    {
        SnapProgressProperty.Changed.AddClassHandler<EffortTrack>((track, e) =>
            track.OnSnapProgressChanged((double)e.NewValue!));
    }

    internal EffortTrack(ReasoningProfile profile, ReasoningSelection initial,
        Action<ReasoningSelection, bool> preview, Action<ReasoningSelection> commit)
    {
        this.profile = profile;
        this.preview = preview;
        this.commit = commit;
        last = profile.Budget is { } budget ? (budget.Maximum - budget.Minimum) / budget.Step : profile.Levels.Length - 1;
        if (last < 0) throw new ArgumentException("Missing scale", nameof(profile));
        Name = "EffortSlider";
        Height = 46;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        stardustTimer.Tick += OnStardustTick;
        selected = profile.Validate(initial);
        Settle(Index(selected), false);
    }

    private int Index(ReasoningSelection value)
    {
        if (profile.Budget is { } range)
            return (value.Budget ?? range.Default) is int n ? (n - range.Minimum) / range.Step : -1;
        return Array.FindIndex(profile.Levels, choice => choice.Id == (value.Level ?? profile.DefaultLevel));
    }

    private ReasoningSelection At(int index)
    {
        if (profile.Budget is { } range)
            return new(Budget: range.Minimum + range.Step * index, Mode: selected.Mode);
        return new(Level: profile.Levels[index].Id, Mode: selected.Mode);
    }

    private double Fraction(int index) => last == 0 ? .5 : (double)Math.Max(index, 0) / last;
    private int Nearest(double fraction) => (int)Math.Round(fraction * last, MidpointRounding.AwayFromZero);
    private double WidthAvailable => Math.Max(1, Bounds.Width - 2 * Inset);
    private double PointerPosition(PointerEventArgs e) =>
        Math.Clamp((e.GetPosition(this).X - Inset) / WidthAvailable, 0, 1);
    private double Strength(double value) => Math.Clamp((value - .58) / .42, 0, 1);
    private bool High(double position) => Strength(position) > .18;

    private void CancelSnap()
    {
        var cts = snapCts;
        snapCts = null;
        isSettling = false;
        if (cts != null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

    private void OnSnapProgressChanged(double progress)
    {
        if (!isSettling) return;
        Position = from + (target - from) * progress;
        intensity = Math.Clamp(startIntensity + (targetIntensity - startIntensity) * progress, 0, 1);
        UpdateStardustPlayback();
        InvalidateVisual();
    }

    private void StartSnap()
    {
        CancelSnap();
        if (effectsStopped || !isAttached)
        {
            Position = target;
            intensity = targetIntensity;
            UpdateStardustPlayback();
            InvalidateVisual();
            return;
        }
        var cts = new CancellationTokenSource();
        snapCts = cts;
        isSettling = true;
        _ = RunSnapAsync(cts);
    }

    private async Task RunSnapAsync(CancellationTokenSource cts)
    {
        try
        {
            await SnapAnimation.RunAsync(this, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (snapCts != cts || cts.IsCancellationRequested) return;
        snapCts = null;
        isSettling = false;
        cts.Dispose();
        Position = target;
        intensity = targetIntensity;
        UpdateStardustPlayback();
        InvalidateVisual();
    }

    private void OnStardustTick(object? sender, EventArgs e)
    {
        if (!ShouldRunStardust)
        {
            StopStardust();
            return;
        }
        int next = (int)(stardustClock.ElapsedMilliseconds * AtlasFps / 1000) % AtlasFrameCount;
        if (next != stardustFrame)
        {
            stardustFrame = next;
            InvalidateVisual();
        }
    }

    private bool ShouldRunStardust =>
        isAttached && !effectsStopped && hasMarker && intensity > StardustThreshold && StardustAtlas.Value != null;

    private void UpdateStardustPlayback()
    {
        if (ShouldRunStardust)
        {
            if (!stardustTimer.IsEnabled)
            {
                if (!stardustClock.IsRunning) stardustClock.Start();
                stardustTimer.Start();
            }
        }
        else
        {
            StopStardust();
        }
    }

    private void StopStardust()
    {
        if (stardustTimer.IsEnabled) stardustTimer.Stop();
        if (stardustClock.IsRunning) stardustClock.Stop();
    }

    internal void StopEffects()
    {
        effectsStopped = true;
        CancelSnap();
        StopStardust();
        var captured = pointer;
        pointer = null;
        captured?.Capture(null);
    }

    private void Settle(int index, bool animate)
    {
        hasMarker = index >= 0;
        from = Position;
        target = Fraction(index);
        startIntensity = intensity;
        targetIntensity = hasMarker ? Strength(target) : 0;
        CancelSnap();
        if (animate && hasMarker && (Math.Abs(target - from) > 0.0001 || Math.Abs(targetIntensity - startIntensity) > 0.0001))
        {
            StartSnap();
        }
        else
        {
            Position = target;
            intensity = targetIntensity;
            UpdateStardustPlayback();
        }
        preview(selected, hasMarker && High(target));
        AutomationProperties.SetName(this, "推理强度 " + profile.Describe(selected));
        InvalidateVisual();
    }

    internal void Reset(ReasoningSelection value)
    {
        var captured = pointer;
        pointer = null;
        captured?.Capture(null);
        selected = profile.Validate(value);
        Settle(Index(selected), true);
    }

    private void Drag(PointerEventArgs e)
    {
        Position = PointerPosition(e);
        intensity = Strength(Position);
        hasMarker = true;
        UpdateStardustPlayback();
        preview(At(Nearest(Position)), High(Position));
        InvalidateVisual();
    }

    private void Select(int index)
    {
        var value = At(Math.Clamp(index, 0, last));
        bool changed = value != selected;
        selected = value;
        Settle(Index(value), true);
        if (changed) commit(value);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (pointer != null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        Focus();
        CancelSnap();
        pointer = e.Pointer;
        pointer.Capture(this);
        Drag(e);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (pointer != e.Pointer) return;
        Drag(e);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (pointer != e.Pointer) return;
        Drag(e);
        pointer = null;
        e.Pointer.Capture(null);
        Select(Nearest(Position));
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (pointer != e.Pointer) return;
        pointer = null;
        Settle(Index(selected), true);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (pointer != null) return;
        int index = Index(selected);
        switch (e.Key)
        {
            case Key.Left: case Key.Down: Select(index - 1); break;
            case Key.Right: case Key.Up: Select(index + 1); break;
            case Key.Home: Select(0); break;
            case Key.End: Select(last); break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnThemeChanged(object? sender, AvaloniaPropertyChangedEventArgs e) => InvalidateVisual();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        isAttached = true;
        effectsStopped = false;
        Palette.TrackStart.PropertyChanged += OnThemeChanged;
        Palette.IntenseStart.PropertyChanged += OnThemeChanged;
        UpdateStardustPlayback();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Palette.TrackStart.PropertyChanged -= OnThemeChanged;
        Palette.IntenseStart.PropertyChanged -= OnThemeChanged;
        isAttached = false;
        StopEffects();
        Position = target;
        intensity = targetIntensity;
        base.OnDetachedFromVisualTree(e);
    }

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var center = Bounds.Height / 2;
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
        if (width < 2 * Inset) return;
        var track = new Rect(3, center - 12, width - 6, 24);
        context.DrawRectangle(Palette.Track, null, track, 12, 12);
        double x = Inset + Position * WidthAvailable;
        if (hasMarker)
        {
            double fillWidth = Math.Clamp(x + 9, 24, width - 6);
            var fillRect = new Rect(3, center - 12, fillWidth, 24);
            fill.GradientStops[0].Color = Palette.Mix(Palette.TrackStart.Color, Palette.IntenseStart.Color, intensity);
            fill.GradientStops[1].Color = Palette.Mix(Palette.TrackEnd.Color, Palette.IntenseEnd.Color, intensity);
            using (context.PushClip(new RoundedRect(fillRect, 12, 12)))
            {
                context.DrawRectangle(fill, null, fillRect);
                if (intensity > StardustThreshold && StardustAtlas.Value is { } atlas)
                    DrawStardust(context, atlas, fillRect);
            }
        }
        if (profile.Budget == null && last <= 24)
        {
            for (int i = 0; i <= last; i++)
            {
                double dot = Inset + Fraction(i) * WidthAvailable;
                context.DrawEllipse(hasMarker && dot <= x ? Palette.OnAction : Palette.Muted, null, new Point(dot, center), 1.8, 1.8);
            }
        }
        if (!hasMarker) return;
        var point = new Point(x, center);
        context.DrawEllipse(Palette.Thumb, new Pen(IsFocused ? Palette.Focus : Palette.ThumbBorder, 1), point, 13, 13);
        if (pointer != null || isSettling)
            context.DrawEllipse(null, new Pen(Palette.Thumb, 1), point, 14, 14);
    }

    private void DrawStardust(DrawingContext context, Bitmap atlas, Rect fillRect)
    {
        int col = stardustFrame % AtlasCols;
        int row = stardustFrame / AtlasCols;
        var src = new Rect(col * AtlasFrameWidth, row * AtlasFrameHeight, AtlasFrameWidth, AtlasFrameHeight);
        using var opacity = context.PushOpacity(Math.Clamp(intensity, 0, 1));
        using var quality = context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality });
        for (double tileX = fillRect.X; tileX < fillRect.Right; tileX += AtlasLogicalWidth)
        {
            var dst = new Rect(tileX, fillRect.Y, AtlasLogicalWidth, fillRect.Height);
            context.DrawImage(atlas, src, dst);
        }
    }
}

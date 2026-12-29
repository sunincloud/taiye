using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ScottPlot;
using ScottPlot.Avalonia;
using Taiye.AI;
using static Taiye.Desktop.Ui;
using Color = Avalonia.Media.Color;
using FontWeight = Avalonia.Media.FontWeight;
using HorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
using VerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace Taiye.Desktop;

// Interactive Math Function & Calculus Plotter powered by ScottPlot.Avalonia (MIT) + MathExpr.
// Supports live parameter sliders, multiple curves, tangent lines, shaded definite integrals, zoom & pan.
internal static class PlotWidget
{
    private sealed record ParamSpec(string Name, string Label, double Min, double Max, double Step, double Value);
    private sealed record SeriesSpec(string Label, string Expr, string? ColorHex, bool Dashed, double[]? Xs, double[]? Ys);
    private sealed record IntegralSpec(string Expr, double From, double To);
    private sealed record TangentSpec(string Expr, double At);

    private static readonly string[] DefaultPalette = ["#226DD6", "#D9468F", "#0D9488", "#D97706", "#7C3AED", "#DC2626"];

    internal static Control? TryCreate(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;

            string titleText = Str(root, "title") ?? "函数图像";
            double xMin = Num(root, "xMin", -6);
            double xMax = Num(root, "xMax", 6);
            if (xMax <= xMin) { xMin = -6; xMax = 6; }
            double? yMin = OptNum(root, "yMin");
            double? yMax = OptNum(root, "yMax");
            string xLabel = Str(root, "xLabel") ?? "x";
            string yLabel = Str(root, "yLabel") ?? "y";

            var paramSpecs = new List<ParamSpec>();
            if (root.TryGetProperty("params", out var pArr) && pArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in pArr.EnumerateArray())
                {
                    var name = Str(p, "name");
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    double min = Num(p, "min", -5);
                    double max = Num(p, "max", 5);
                    if (max <= min) max = min + 10;
                    double step = Math.Max(0.01, Num(p, "step", (max - min) / 50.0));
                    double val = Math.Clamp(Num(p, "value", (min + max) / 2.0), min, max);
                    paramSpecs.Add(new(name, Str(p, "label") ?? name, min, max, step, val));
                }
            }

            var seriesSpecs = new List<SeriesSpec>();
            if (root.TryGetProperty("series", out var sArr) && sArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var s in sArr.EnumerateArray())
                {
                    var expr = Str(s, "expr") ?? "";
                    double[]? xs = NumArray(s, "xs");
                    double[]? ys = NumArray(s, "ys");
                    if (expr.Length == 0 && (xs == null || ys == null || xs.Length != ys.Length)) continue;
                    seriesSpecs.Add(new(Str(s, "label") ?? expr, expr, Str(s, "color"), Bool(s, "dashed"), xs, ys));
                }
            }
            if (seriesSpecs.Count == 0 && Str(root, "expr") is { Length: > 0 } singleExpr)
                seriesSpecs.Add(new(singleExpr, singleExpr, null, false, null, null));
            if (seriesSpecs.Count == 0) return null;

            IntegralSpec? integral = null;
            if (root.TryGetProperty("integral", out var ig) && ig.ValueKind == JsonValueKind.Object)
            {
                var expr = Str(ig, "expr") ?? seriesSpecs[0].Expr;
                if (!string.IsNullOrWhiteSpace(expr))
                    integral = new(expr, Num(ig, "from", 0), Num(ig, "to", 2));
            }
            TangentSpec? tangent = null;
            if (root.TryGetProperty("tangent", out var tg) && tg.ValueKind == JsonValueKind.Object)
            {
                var expr = Str(tg, "expr") ?? seriesSpecs[0].Expr;
                if (!string.IsNullOrWhiteSpace(expr))
                    tangent = new(expr, Num(tg, "at", 1));
            }

            var compiledSeries = seriesSpecs.Select(s => (Spec: s, Expr: s.Expr.Length > 0 ? MathExpr.TryParse(s.Expr) : null)).ToArray();
            var compiledIntegral = integral != null ? MathExpr.TryParse(integral.Expr) : null;
            var compiledTangent = tangent != null ? MathExpr.TryParse(tangent.Expr) : null;

            var paramValues = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in paramSpecs) paramValues[p.Name] = p.Value;

            var plotControl = new AvaPlot { Height = 290, HorizontalAlignment = HorizontalAlignment.Stretch };
            var readout = Label("", 12.5, Accent, FontWeight.Medium);
            readout.TextWrapping = TextWrapping.Wrap;

            void RenderPlot(bool resetLimits)
            {
                var plt = plotControl.Plot;
                var savedLimits = resetLimits ? (AxisLimits?)null : plt.Axes.GetLimits();
                plt.Clear();

                bool dark = Palette.Current.Dark;
                var bg = ToSp(Palette.Surface.Color);
                var fg = ToSp(Palette.Ink.Color);
                var gridColor = ToSp(Palette.Line.Color);
                plt.FigureBackground.Color = bg;
                plt.DataBackground.Color = bg;
                plt.Axes.Color(fg);
                plt.Grid.MajorLineColor = gridColor;
                plt.Axes.Bottom.Label.Text = xLabel;
                plt.Axes.Left.Label.Text = yLabel;
                plt.Axes.Bottom.Label.ForeColor = fg;
                plt.Axes.Left.Label.ForeColor = fg;
                plt.Axes.Bottom.Label.FontSize = 12;
                plt.Axes.Left.Label.FontSize = 12;

                // Coordinate origin crosshairs
                var zeroX = plt.Add.HorizontalLine(0);
                zeroX.Color = fg.WithAlpha(0.35);
                zeroX.LineWidth = 1;
                var zeroY = plt.Add.VerticalLine(0);
                zeroY.Color = fg.WithAlpha(0.35);
                zeroY.LineWidth = 1;

                var infoParts = new List<string>();
                const int samples = 360;
                double dx = (xMax - xMin) / (samples - 1);

                // Shaded definite integral region
                if (integral != null && compiledIntegral != null)
                {
                    double a = Math.Min(integral.From, integral.To);
                    double b = Math.Max(integral.From, integral.To);
                    const int n = 120;
                    var polyXs = new double[n + 2];
                    var polyYs = new double[n + 2];
                    double sum = 0;
                    double h = (b - a) / n;
                    for (int i = 0; i <= n; i++)
                    {
                        double x = a + i * h;
                        double y = compiledIntegral.Evaluate(x, paramValues);
                        if (!double.IsFinite(y)) y = 0;
                        polyXs[i] = x;
                        polyYs[i] = y;
                        double w = i == 0 || i == n ? 1 : (i % 2 == 0 ? 2 : 4);
                        sum += w * y;
                    }
                    polyXs[n + 1] = a; polyYs[n + 1] = 0;
                    // Close polygon back along y=0
                    var coords = new List<Coordinates>(n + 3);
                    coords.Add(new Coordinates(a, 0));
                    for (int i = 0; i <= n; i++) coords.Add(new Coordinates(polyXs[i], polyYs[i]));
                    coords.Add(new Coordinates(b, 0));
                    var poly = plt.Add.Polygon(coords.ToArray());
                    var accentSp = ToSp(Palette.Accent.Color);
                    poly.FillColor = accentSp.WithAlpha(0.22);
                    poly.LineWidth = 0;
                    double area = sum * h / 3.0;
                    if (integral.From > integral.To) area = -area;
                    infoParts.Add($"∫[{integral.From:G3}, {integral.To:G3}] ≈ {area:F3}");
                }

                for (int idx = 0; idx < compiledSeries.Length; idx++)
                {
                    var (spec, expr) = compiledSeries[idx];
                    var hex = spec.ColorHex ?? DefaultPalette[idx % DefaultPalette.Length];
                    var spColor = Color.TryParse(hex, out var parsed) ? ToSp(parsed) : ToSp(Palette.Accent.Color);
                    if (spec.Xs != null && spec.Ys != null)
                    {
                        var sc = plt.Add.Scatter(spec.Xs, spec.Ys);
                        sc.Color = spColor;
                        sc.LineWidth = 2.2f;
                        sc.MarkerSize = 5;
                        sc.LegendText = spec.Label;
                    }
                    else if (expr != null)
                    {
                        var xs = new double[samples];
                        var ys = new double[samples];
                        for (int i = 0; i < samples; i++)
                        {
                            double x = xMin + i * dx;
                            double y = expr.Evaluate(x, paramValues);
                            xs[i] = x;
                            ys[i] = double.IsFinite(y) && Math.Abs(y) < 1e4 ? y : double.NaN;
                        }
                        var sc = plt.Add.ScatterLine(xs, ys);
                        sc.Color = spColor;
                        sc.LineWidth = 2.3f;
                        if (spec.Dashed) sc.LinePattern = LinePattern.Dashed;
                        sc.LegendText = spec.Label;
                    }
                }

                // Tangent line at x0
                if (tangent != null && compiledTangent != null)
                {
                    double x0 = tangent.At;
                    double y0 = compiledTangent.Evaluate(x0, paramValues);
                    const double eps = 1e-4;
                    double slope = (compiledTangent.Evaluate(x0 + eps, paramValues) - compiledTangent.Evaluate(x0 - eps, paramValues)) / (2 * eps);
                    if (double.IsFinite(y0) && double.IsFinite(slope))
                    {
                        double span = (xMax - xMin) * 0.35;
                        var tx = new[] { x0 - span, x0 + span };
                        var ty = new[] { y0 - slope * span, y0 + slope * span };
                        var tl = plt.Add.ScatterLine(tx, ty);
                        tl.Color = ToSp(Palette.Warning.Color);
                        tl.LineWidth = 1.8f;
                        tl.LinePattern = LinePattern.Dotted;
                        var pt = plt.Add.Marker(x0, y0);
                        pt.Color = ToSp(Palette.Warning.Color);
                        pt.Size = 8;
                        infoParts.Add($"x={x0:G3}: y={y0:F2}, k={slope:F2}");
                    }
                }

                plt.ShowLegend(Alignment.UpperRight);
                plt.Legend.BackgroundColor = bg.WithAlpha(dark ? 0.85 : 0.9);
                plt.Legend.FontColor = fg;
                plt.Legend.OutlineColor = gridColor;

                if (savedLimits.HasValue)
                {
                    plt.Axes.SetLimits(savedLimits.Value);
                }
                else if (yMin.HasValue && yMax.HasValue && yMax > yMin)
                {
                    plt.Axes.SetLimits(xMin, xMax, yMin.Value, yMax.Value);
                }
                else
                {
                    plt.Axes.AutoScale();
                    var lim = plt.Axes.GetLimits();
                    double lo = Math.Clamp(lim.Bottom, -20, 20);
                    double hi = Math.Clamp(lim.Top, -20, 20);
                    if (hi - lo < 1) { lo -= 2; hi += 2; }
                    plt.Axes.SetLimits(xMin, xMax, lo, hi);
                }

                readout.Text = string.Join("   ·   ", infoParts);
                readout.IsVisible = infoParts.Count > 0;
                plotControl.Refresh();
            }

            var sliderRows = Col(Space.Sm);
            foreach (var p in paramSpecs)
            {
                var valLabel = Label(p.Value.ToString("G4"), 12.5, Accent, FontWeight.SemiBold);
                valLabel.MinWidth = 42;
                valLabel.HorizontalAlignment = HorizontalAlignment.Right;
                var slider = new Slider
                {
                    Minimum = p.Min, Maximum = p.Max, Value = p.Value,
                    SmallChange = p.Step, LargeChange = p.Step * 5,
                    TickFrequency = p.Step, IsSnapToTickEnabled = true,
                    VerticalAlignment = VerticalAlignment.Center
                };
                slider.PropertyChanged += (_, e) =>
                {
                    if (e.Property != Slider.ValueProperty) return;
                    double v = Math.Round(slider.Value, 4);
                    paramValues[p.Name] = v;
                    valLabel.Text = v.ToString("G4");
                    RenderPlot(resetLimits: false);
                };
                var nameLabel = Label(p.Label, 12.5, Muted);
                nameLabel.MinWidth = 64;
                sliderRows.Children.Add(Cells("Auto,*,Auto", "Auto",
                    (nameLabel, 0, 0), (slider, 1, 0), (valLabel, 2, 0)));
            }

            var resetBtn = IconButton("retry", "重置坐标视图", () => RenderPlot(resetLimits: true), size: 15, color: Muted);
            resetBtn.Width = resetBtn.Height = 30;
            var header = Cells("*,Auto", "Auto",
                (Row(6, Icon("math", 15, Accent), Label(titleText, 13.5, Ink, FontWeight.SemiBold)), 0, 0),
                (resetBtn, 1, 0));

            var plotFrame = Card(plotControl, Space.RadiusMd, Surface);
            plotFrame.ClipToBounds = true;
            plotFrame.BorderBrush = Palette.Line;
            plotFrame.BorderThickness = new(1);

            var content = Col(Space.Sm, header, plotFrame);
            if (readout.Text?.Length > 0 || integral != null || tangent != null) content.Children.Add(readout);
            if (paramSpecs.Count > 0) content.Children.Add(sliderRows);

            var card = Card(content, Space.RadiusLg, Subtle);
            card.Name = "PlotWidget";
            card.Padding = new(Space.Md);
            card.BorderBrush = Palette.Line;
            card.BorderThickness = new(1);

            void OnTheme(object? s, AvaloniaPropertyChangedEventArgs e) => RenderPlot(resetLimits: false);
            card.AttachedToVisualTree += (_, _) => { Palette.Surface.PropertyChanged += OnTheme; RenderPlot(resetLimits: true); };
            card.DetachedFromVisualTree += (_, _) => Palette.Surface.PropertyChanged -= OnTheme;
            RenderPlot(resetLimits: true);
            return card;
        }
        catch { return null; }
    }

    private static ScottPlot.Color ToSp(Color c) => new(c.R, c.G, c.B, c.A);
    private static string? Str(JsonElement el, string name) => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static double Num(JsonElement el, string name, double fallback) => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) ? n : fallback;
    private static double? OptNum(JsonElement el, string name) => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) ? n : null;
    private static bool Bool(JsonElement el, string name) => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    private static double[]? NumArray(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return null;
        var list = new List<double>();
        foreach (var item in v.EnumerateArray())
            if (item.ValueKind == JsonValueKind.Number && item.TryGetDouble(out var n)) list.Add(n);
        return list.Count > 0 ? list.ToArray() : null;
    }
}

using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using CSharpMath.Atom;
using CSharpMath.SkiaSharp;
using SkiaSharp;
using Taiye.Storage;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

// Renders LaTeX directly as native Skia vector paths via ICustomDrawOperation at exact display DPI
// (zero bitmap rasterization, zero resampling blur, instant theme recoloring).
internal sealed class MathView : Control
{
    private readonly MathPainter painter;
    private readonly float drawX;
    private readonly float baselineY;

    internal string LaTeX => painter.LaTeX ?? "";

    internal MathView(MathPainter painter, double width, double height, float drawX, float baselineY, bool inline, double opticalOffsetY)
    {
        this.painter = painter;
        this.drawX = drawX;
        this.baselineY = baselineY;
        Width = width;
        Height = height;
        HorizontalAlignment = HorizontalAlignment.Left;
        Margin = inline ? new Thickness(2, 0, 2, 0) : new Thickness(0);
        if (opticalOffsetY > 0.2)
            RenderTransform = new TranslateTransform(0, opticalOffsetY);
    }

    private void OnInkChanged(object? sender, AvaloniaPropertyChangedEventArgs e) => InvalidateVisual();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Palette.Ink.PropertyChanged += OnInkChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Palette.Ink.PropertyChanged -= OnInkChanged;
        base.OnDetachedFromVisualTree(e);
    }

    public override void Render(DrawingContext context)
    {
        var ink = Palette.Ink.Color;
        var color = new SKColor(ink.R, ink.G, ink.B, ink.A);
        context.Custom(new VectorMathDrawOp(new Rect(Bounds.Size), painter, color, drawX, baselineY));
    }

    private sealed class VectorMathDrawOp(Rect bounds, MathPainter painter, SKColor color, float drawX, float baselineY) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public void Dispose() { }
        public bool Equals(ICustomDrawOperation? other) => false;
        public bool HitTest(Point p) => bounds.Contains(p);

        public void Render(ImmediateDrawingContext context)
        {
            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature == null) return;
            using var lease = leaseFeature.Lease();
            var canvas = lease.SkCanvas;
            canvas.Save();
            painter.TextColor = color;
            painter.AntiAlias = true;
            painter.Draw(canvas, drawX, baselineY);
            canvas.Restore();
        }
    }
}

internal sealed record WidgetHost(
    Action<string>? OnCopy = null,
    Action<Control>? OnZoom = null,
    Action<QuizWidget.AiCheckRequest>? OnAiCheck = null,
    IReadOnlyList<SearchSource>? Sources = null);

internal static class RichText
{
    private const float PadX = 2f;
    private const float PadY = 2f;

    internal static IEnumerable<Control> Blocks(string text, WidgetHost? host = null)
    {
        var normalized = text.ReplaceLineEndings("\n")
            .Replace(@"\[", "$$").Replace(@"\]", "$$")
            .Replace(@"\(", "$").Replace(@"\)", "$");
        // A bold span can enclose both a label and a display equation ($$...$$).
        normalized = Regex.Replace(normalized, @"\*\*([^\r\n]*?)\*\*", m =>
        {
            var body = m.Groups[1].Value;
            int idx = body.IndexOf("$$", StringComparison.Ordinal);
            if (idx < 0) return m.Value;
            return idx > 0 ? "**" + body[..idx] + "**" + body[idx..] : body;
        });

        foreach (var part in Regex.Split(normalized, @"(```[\s\S]*?```|\$\$[\s\S]*?\$\$)"))
        {
            if (part.StartsWith("```") && part.Length >= 6)
            {
                var inner = part[3..^3];
                var lang = "";
                var body = inner;
                int nl = inner.IndexOf('\n');
                if (nl >= 0)
                {
                    lang = inner[..nl].Trim().ToLowerInvariant();
                    body = inner[(nl + 1)..];
                }
                if (TryBuildWidget(lang, body.Trim(), host) is { } widget)
                    yield return widget;
                else
                    yield return CodeCard(body.TrimEnd());
            }
            else if (part.StartsWith("$$") && part.Length >= 4)
            {
                var latex = part[2..^2].Trim();
                if (Formula(latex, 19, inline: false) is { } display)
                {
                    yield return new Viewbox
                    {
                        Child = display,
                        Stretch = Stretch.Uniform,
                        StretchDirection = StretchDirection.DownOnly,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new(0, 6, 0, 6)
                    };
                }
                else yield return Plain(part);
            }
            else
            {
                var lines = part.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < lines.Length; i++)
                {
                    if (i + 1 < lines.Length && IsTableRow(lines[i]) && IsTableSeparator(lines[i + 1]))
                    {
                        var headers = ParseTableCells(lines[i]);
                        var rows = new List<string[]>();
                        i += 2;
                        while (i < lines.Length && IsTableRow(lines[i]))
                        {
                            rows.Add(ParseTableCells(lines[i]));
                            i++;
                        }
                        i--;
                        yield return StudyWidgets.BuildTable(null, headers, rows, filterable: false);
                        continue;
                    }
                    yield return RenderLine(lines[i], host?.Sources);
                }
            }
        }
    }

    internal static Control? TryBuildWidget(string lang, string payload, WidgetHost? host) => lang switch
    {
        "svg" or "taiye-svg" => SvgWidget.TryCreate(payload, host?.OnCopy, host?.OnZoom),
        "taiye-plot" => PlotWidget.TryCreate(payload),
        "taiye-quiz" => QuizWidget.TryCreate(payload, host?.OnAiCheck),
        "taiye-flashcards" => StudyWidgets.TryCreateFlashcards(payload),
        "taiye-timeline" => StudyWidgets.TryCreateTimeline(payload),
        "taiye-calc" => StudyWidgets.TryCreateCalculator(payload),
        "taiye-table" => StudyWidgets.TryCreateTable(payload),
        _ => null
    };

    internal static bool IsWidgetFence(string lang) => lang is
        "svg" or "taiye-svg" or "taiye-plot" or "taiye-quiz" or "taiye-flashcards" or
        "taiye-timeline" or "taiye-calc" or "taiye-table";

    private static bool IsTableRow(string line) => line.Contains('|') && line.Trim().Trim('|').Length > 0;
    private static bool IsTableSeparator(string line) =>
        Regex.IsMatch(line.Trim(), @"^\|?(\s*:?-{2,}:?\s*\|)+\s*:?-{2,}:?\s*\|?$");
    private static string[] ParseTableCells(string line) =>
        line.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();

    internal static Control CodeCard(string code)
    {
        var block = Plain(code);
        block.FontFamily = new FontFamily("Consolas, DejaVu Sans Mono, monospace");
        block.FontSize = 13.5;
        block.LineHeight = 22;
        var scroll = new ScrollViewer
        {
            Content = block,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var card = Card(scroll, Space.RadiusMd, Subtle);
        card.Padding = new(Space.Md);
        return card;
    }

    internal static SelectableTextBlock RenderLine(string raw, IReadOnlyList<SearchSource>? sources = null)
    {
        var line = Regex.Replace(raw, @"^[-*] ", "• ");
        var title = Regex.IsMatch(line, @"^#{1,6} ");
        var paragraph = Plain(null);
        if (title)
        {
            line = line.TrimStart('#', ' ');
            paragraph.FontSize = 17;
            paragraph.FontWeight = FontWeight.SemiBold;
            paragraph.Margin = new(0, 6, 0, 0);
        }
        if (!HasInlineMarkup(line, sources is { Count: > 0 }))
        {
            paragraph.Text = line;
        }
        else
        {
            bool hasMath = AppendFormatted(paragraph.Inlines!, line, bold: false, sources);
            if (hasMath)
            {
                // Do not clip tall inline formulas (limits, fractions, integrals) with a fixed LineHeight.
                paragraph.LineHeight = double.NaN;
                paragraph.LineSpacing = 8;
            }
        }
        return paragraph;
    }

    private static bool HasInlineMarkup(string line, bool hasSources = false) =>
        line.Contains("**", StringComparison.Ordinal) || line.Contains('`') || line.Contains('$') ||
        line.Contains("](http", StringComparison.OrdinalIgnoreCase) || (hasSources && line.Contains('['));

    private static bool AppendFormatted(InlineCollection inlines, string text, bool bold, IReadOnlyList<SearchSource>? sources = null)
    {
        bool hasMath = false;
        string citePart = sources is { Count: > 0 } ? @"|\[\d{1,2}\]" : "";
        var pattern = bold
            ? $@"(`[^`]+`|\$(?!\s)[^$\n]+?(?<!\s)\$|\[[^\]\n]+\]\(https?://[^\s\)]+\){citePart})"
            : $@"(\*\*.+?\*\*|`[^`]+`|\$(?!\s)[^$\n]+?(?<!\s)\$|\[[^\]\n]+\]\(https?://[^\s\)]+\){citePart})";
        var chunks = Regex.Split(text, pattern);
        foreach (var s in chunks)
        {
            if (s.Length == 0) continue;
            if (!bold && s.StartsWith("**") && s.EndsWith("**") && s.Length > 4)
            {
                if (AppendFormatted(inlines, s[2..^2], bold: true, sources)) hasMath = true;
                continue;
            }
            if (sources is { Count: > 0 } && s.Length is 3 or 4 && s[0] == '[' && s[^1] == ']' &&
                int.TryParse(s[1..^1], out int citeNum) && citeNum >= 1 && citeNum <= sources.Count)
            {
                var src = sources[citeNum - 1];
                var badgeText = new TextBlock
                {
                    Text = citeNum.ToString(),
                    FontSize = 11,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = Accent,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var badge = new Border
                {
                    Child = badgeText,
                    Background = Selected,
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(5, 0),
                    MinWidth = 18,
                    Height = 18,
                    Margin = new Thickness(2, 0, 2, 0),
                    Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
                };
                string host = Uri.TryCreate(src.Url, UriKind.Absolute, out var cu) ? cu.Host : src.Url;
                var tip = string.IsNullOrWhiteSpace(src.Snippet)
                    ? $"{src.Title}\n{host}"
                    : $"{src.Title}\n{host}\n{src.Snippet}";
                ToolTip.SetTip(badge, tip);
                var targetUrl = src.Url;
                badge.PointerPressed += (_, e) =>
                {
                    if (!e.GetCurrentPoint(badge).Properties.IsLeftButtonPressed) return;
                    ResponseStatus.OpenExternalUrl(targetUrl);
                    e.Handled = true;
                };
                inlines.Add(new InlineUIContainer(badge) { BaselineAlignment = BaselineAlignment.Center });
                continue;
            }
            if (s.StartsWith('[') && s.EndsWith(')') && s.IndexOf("](", StringComparison.Ordinal) is int split && split > 1)
            {
                var linkText = s[1..split];
                var url = s[(split + 2)..^1];
                if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                    (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                {
                    var link = new TextBlock
                    {
                        Text = linkText,
                        Foreground = Accent,
                        FontSize = 15,
                        FontWeight = bold ? FontWeight.SemiBold : FontWeight.Medium,
                        TextDecorations = TextDecorations.Underline,
                        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
                    };
                    ToolTip.SetTip(link, url);
                    link.PointerPressed += (_, e) =>
                    {
                        if (!e.GetCurrentPoint(link).Properties.IsLeftButtonPressed) return;
                        ResponseStatus.OpenExternalUrl(url);
                        e.Handled = true;
                    };
                    inlines.Add(new InlineUIContainer(link) { BaselineAlignment = BaselineAlignment.Baseline });
                    continue;
                }
            }
            if (s.StartsWith('`') && s.EndsWith('`') && s.Length > 2)
            {
                inlines.Add(new Run(s[1..^1])
                {
                    Background = Subtle,
                    FontFamily = new FontFamily("Consolas, DejaVu Sans Mono, monospace"),
                    FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal
                });
                continue;
            }
            if (s.StartsWith('$') && s.EndsWith('$') && s.Length > 2 &&
                Formula(s[1..^1], 16, inline: true) is { } math)
            {
                hasMath = true;
                inlines.Add(new InlineUIContainer(math) { BaselineAlignment = BaselineAlignment.Baseline });
                continue;
            }
            var run = new Run(s);
            if (bold) run.FontWeight = FontWeight.SemiBold;
            inlines.Add(run);
        }
        return hasMath;
    }

    internal static SelectableTextBlock Plain(string? s) => new()
    {
        Text = s,
        Foreground = Ink,
        TextWrapping = TextWrapping.Wrap,
        FontSize = 15,
        LineHeight = 26
    };

    internal static string CleanLatex(string latex)
    {
        latex = latex.Replace(@"\boxed{", "{")
            .Replace(@"\displaystyle", "")
            .Replace(@"\dfrac", @"\frac")
            .Replace(@"\tfrac", @"\frac")
            .Replace(@"\cfrac", @"\frac")
            .Replace(@"\operatorname", @"\mathrm")
            .Replace(@"\boldsymbol", @"\mathbf")
            .Replace(@"\implies", @"\Rightarrow ")
            .Replace(@"\iff", @"\Leftrightarrow ")
            .Replace(@"\leqslant", @"\le ")
            .Replace(@"\geqslant", @"\ge ")
            .Replace(@"\dots", @"\ldots ")
            .Replace(@"\lvert", "|")
            .Replace(@"\rvert", "|")
            .Replace(@"\lVert", @"\|")
            .Replace(@"\rVert", @"\|")
            .Replace(@"\vert", "|")
            .Replace(@"\Vert", @"\|")
            .Replace(@"\middle", "")
            .Replace(@"\begin{align*}", @"\begin{aligned}")
            .Replace(@"\end{align*}", @"\end{aligned}")
            .Replace(@"\begin{align}", @"\begin{aligned}")
            .Replace(@"\end{align}", @"\end{aligned}")
            .Replace(@"\begin{gather*}", @"\begin{gathered}")
            .Replace(@"\end{gather*}", @"\end{gathered}")
            .Replace(@"\begin{gather}", @"\begin{gathered}")
            .Replace(@"\end{gather}", @"\end{gathered}")
            .Replace(@"\begin{equation*}", "")
            .Replace(@"\end{equation*}", "")
            .Replace(@"\begin{equation}", "")
            .Replace(@"\end{equation}", "");

        latex = Regex.Replace(latex, @"\\(?:x|b)?cancel\{", "{");
        latex = Regex.Replace(latex, @"\\tag\*?\{([^{}]*)\}", @"\quad ($1)");
        latex = Regex.Replace(latex, @"\\xrightarrow\{([^{}]*)\}", @"{\rightarrow}^{$1}");
        latex = Regex.Replace(latex, @"\\xleftarrow\{([^{}]*)\}", @"{\leftarrow}^{$1}");

        // CSharpMath 0.5.1 does not support manual delimiter sizing commands (\big, \Big, \bigg, \Bigg and l/r/m variants).
        // Upgrade balanced pairs (e.g. \Big[\frac{x^2}{2}\Big]_0^2) to \left...\right so tall fractions keep proper bracket height,
        // and strip any remaining unpaired sizing prefix (e.g. F(x)\Big|_a^b -> F(x)|_a^b).
        latex = NormalizeBigDelimiters(latex);
        return latex.Trim();
    }

    private static string NormalizeBigDelimiters(string latex)
    {
        if (!latex.Contains("big", StringComparison.OrdinalIgnoreCase)) return latex;
        // Convert balanced pairs of \Big[ ... \Big], \Big( ... \Big), \Big\{ ... \Big\} to \left...\right.
        var pairs = new (string Open, string Close, string Left, string Right)[]
        {
            (@"\[", @"\]", @"\left[", @"\right]"),
            (@"\(", @"\)", @"\left(", @"\right)"),
            (@"\\\{", @"\\\}", @"\left\{", @"\right\}")
        };
        foreach (var (open, close, left, right) in pairs)
        {
            string pattern = $@"\\(?:big|Big|bigg|Bigg)[l]?\s*{open}((?:(?!(?:\\(?:big|Big|bigg|Bigg)[lr]?\s*(?:{open}|{close}))).)+?)\\(?:big|Big|bigg|Bigg)[r]?\s*{close}";
            for (int pass = 0; pass < 4; pass++)
            {
                var updated = Regex.Replace(latex, pattern, m => $"{left}{m.Groups[1].Value}{right}", RegexOptions.Singleline);
                if (updated == latex) break;
                latex = updated;
            }
        }
        // Strip any remaining \big / \Big / \bigg / \Bigg (and l/r/m variants) before delimiters.
        latex = Regex.Replace(latex, @"\\(?:big|Big|bigg|Bigg)[lrm]?(?=\s*(?:[\[\]\(\)\|\.]|\\[\{\}\|]|\\langle|\\rangle|\\lfloor|\\rfloor|\\lceil|\\rceil))", "");
        return latex;
    }

    private static MathPainter? TryBuildPainter(string latex, float fontDip, bool inline, out System.Drawing.RectangleF rect)
    {
        var painter = new MathPainter
        {
            LaTeX = latex,
            FontSize = fontDip,
            LineStyle = inline ? LineStyle.Text : LineStyle.Display,
            AntiAlias = true
        };
        rect = painter.Measure();
        if (painter.ErrorMessage != null || rect.Width is <= 0 or > 3200 || rect.Height is <= 0 or > 1200)
            return null;
        return painter;
    }

    internal static MathView? Formula(string latex, float fontDip, bool inline)
    {
        if (latex.Length is 0 or > 1600) return null;
        try
        {
            var cleaned = CleanLatex(latex);
            // Uses CSharpMath's built-in Latin Modern Math directly as Skia vector paths at native display DPI.
            var painter = TryBuildPainter(cleaned, fontDip, inline, out var rect);
            if (painter == null && (cleaned.Contains(@"\left", StringComparison.Ordinal) || cleaned.Contains(@"\right", StringComparison.Ordinal)))
            {
                // Fallback for unbalanced \left / \right delimiters.
                var stripped = Regex.Replace(cleaned, @"\\(?:left|right)(?=\s*(?:[\[\]\(\)\|\.]|\\[\{\}\|]))", "");
                painter = TryBuildPainter(stripped, fontDip, inline, out rect);
            }
            if (painter == null) return null;

            float ascent = Math.Max(0, -rect.Top);
            float descent = Math.Max(0, rect.Bottom);
            float drawX = PadX - rect.Left;
            float padBottom = inline ? 1.5f : PadY;
            double width = Math.Max(1, Math.Ceiling(rect.Width + PadX * 2));
            double height = Math.Max(1, Math.Ceiling(ascent + PadY + descent + padBottom));
            float baselineY = PadY + ascent;
            double opticalOffsetY = inline ? descent + padBottom : 0;

            return new MathView(painter, width, height, drawX, baselineY, inline, opticalOffsetY);
        }
        catch { return null; }
    }
}

// Incremental block-locked Markdown renderer for streaming responses:
// Completed paragraphs, headings, fenced code blocks and display equations are rendered ONCE and frozen forever;
// only the single active trailing line/block updates on a throttled ~110ms cadence.
internal sealed class StreamingMarkdownView : IDisposable
{
    private readonly WidgetHost? host;
    private readonly StackPanel committed = Col(Space.Md - 2);
    private readonly ContentControl tailHost = new();
    private readonly StackPanel root;
    private readonly StringBuilder buffer = new();
    private readonly DispatcherTimer throttle = new() { Interval = TimeSpan.FromMilliseconds(110) };
    private SelectableTextBlock? activeCodeText;
    private Control? activeCodeCard;
    private string lastTailRendered = "";
    private bool dirty;
    private bool finished;

    public Control View => root;
    internal int CommittedBlockCount => committed.Children.Count;

    public StreamingMarkdownView(WidgetHost? host = null)
    {
        this.host = host;
        root = Col(Space.Md - 2, committed, tailHost);
        root.Name = "StreamingMarkdown";
        throttle.Tick += (_, _) => FlushPending();
    }

    public void Append(string chunk)
    {
        if (finished || string.IsNullOrEmpty(chunk)) return;
        buffer.Append(chunk);
        dirty = true;
        if (!throttle.IsEnabled)
        {
            FlushPending();
            throttle.Start();
        }
    }

    public void Finish()
    {
        if (finished) return;
        finished = true;
        throttle.Stop();
        CommitReadyBlocks(final: true);
        tailHost.Content = null;
        activeCodeText = null;
        activeCodeCard = null;
    }

    private void FlushPending()
    {
        if (!dirty)
        {
            throttle.Stop();
            return;
        }
        dirty = false;
        CommitReadyBlocks(final: false);
        RenderTail();
    }

    private void CommitReadyBlocks(bool final)
    {
        while (buffer.Length > 0)
        {
            var text = buffer.ToString().ReplaceLineEndings("\n")
                .Replace(@"\[", "$$").Replace(@"\]", "$$")
                .Replace(@"\(", "$").Replace(@"\)", "$");
            if (text.Length != buffer.Length)
            {
                buffer.Clear();
                buffer.Append(text);
            }

            var trimmedStart = text.TrimStart('\n');
            if (trimmedStart.Length != text.Length)
            {
                buffer.Remove(0, text.Length - trimmedStart.Length);
                text = trimmedStart;
                if (text.Length == 0) break;
            }

            // 1. Fenced code block ```...```
            if (text.StartsWith("```", StringComparison.Ordinal))
            {
                int close = text.IndexOf("```", 3, StringComparison.Ordinal);
                if (close < 0)
                {
                    if (!final) break;
                    var raw = text[3..];
                    if (raw.Contains('\n')) raw = raw[(raw.IndexOf('\n') + 1)..];
                    committed.Children.Add(RichText.CodeCard(raw.TrimEnd()));
                    buffer.Clear();
                    break;
                }
                int end = close + 3;
                var block = text[..end];
                buffer.Remove(0, end);
                activeCodeText = null;
                activeCodeCard = null;
                foreach (var c in RichText.Blocks(block, host)) committed.Children.Add(c);
                continue;
            }

            // 2. Display math block $$...$$
            if (text.StartsWith("$$", StringComparison.Ordinal))
            {
                int close = text.IndexOf("$$", 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    if (!final) break;
                    committed.Children.Add(RichText.Plain(text));
                    buffer.Clear();
                    break;
                }
                int end = close + 2;
                var block = text[..end];
                buffer.Remove(0, end);
                foreach (var c in RichText.Blocks(block, host)) committed.Children.Add(c);
                continue;
            }

            // 3. Regular text/heading/bullet line: commit as soon as a newline terminates it
            //    (unless an inline $$ or ``` starts on that line and hasn't closed yet).
            int nl = text.IndexOf('\n');
            int fenceIdx = text.IndexOf("```", StringComparison.Ordinal);
            int mathIdx = text.IndexOf("$$", StringComparison.Ordinal);
            if (fenceIdx > 0 && (nl < 0 || fenceIdx < nl))
            {
                var prefix = text[..fenceIdx].Trim();
                buffer.Remove(0, fenceIdx);
                if (prefix.Length > 0)
                    foreach (var c in RichText.Blocks(prefix, host)) committed.Children.Add(c);
                continue;
            }
            if (mathIdx > 0 && (nl < 0 || mathIdx < nl))
            {
                if (nl < 0 && !final) break;
                var lineEnd = nl >= 0 ? nl + 1 : text.Length;
                var line = text[..lineEnd];
                int closeMath = line.IndexOf("$$", mathIdx + 2, StringComparison.Ordinal);
                if (closeMath < 0 && !final) break;
                buffer.Remove(0, lineEnd);
                foreach (var c in RichText.Blocks(line, host)) committed.Children.Add(c);
                continue;
            }
            if (nl >= 0)
            {
                // Hold GFM table lines until the blank line / non-table line terminates the table.
                var firstLine = text[..nl].Trim();
                if (firstLine.Contains('|'))
                {
                    int nextNl = text.IndexOf('\n', nl + 1);
                    if (nextNl < 0 && !final) break;
                    var secondLine = (nextNl >= 0 ? text[(nl + 1)..nextNl] : text[(nl + 1)..]).Trim();
                    if (Regex.IsMatch(secondLine, @"^\|?(\s*:?-{2,}:?\s*\|)+\s*:?-{2,}:?\s*\|?$"))
                    {
                        int pos = nextNl >= 0 ? nextNl + 1 : text.Length;
                        bool ended = final;
                        while (pos < text.Length)
                        {
                            int rowNl = text.IndexOf('\n', pos);
                            if (rowNl < 0) { if (final) pos = text.Length; break; }
                            var rowText = text[pos..rowNl].Trim();
                            if (!rowText.Contains('|')) { ended = true; break; }
                            pos = rowNl + 1;
                        }
                        if (!ended) break;
                        var tableChunk = text[..pos];
                        buffer.Remove(0, pos);
                        foreach (var c in RichText.Blocks(tableChunk, host)) committed.Children.Add(c);
                        continue;
                    }
                }
                buffer.Remove(0, nl + 1);
                if (firstLine.Length > 0)
                    committed.Children.Add(RichText.RenderLine(firstLine));
                continue;
            }
            if (final)
            {
                var last = text.Trim();
                buffer.Clear();
                if (last.Length > 0)
                    foreach (var c in RichText.Blocks(last, host)) committed.Children.Add(c);
            }
            break;
        }
    }

    private void RenderTail()
    {
        var tail = buffer.ToString();
        if (tail.Length == 0)
        {
            if (tailHost.Content != null) tailHost.Content = null;
            lastTailRendered = "";
            return;
        }
        if (tail == lastTailRendered) return;
        lastTailRendered = tail;

        if (tail.StartsWith("```", StringComparison.Ordinal))
        {
            var body = tail[3..];
            int firstNl = body.IndexOf('\n');
            var lang = (firstNl >= 0 ? body[..firstNl] : body).Trim().ToLowerInvariant();
            if (RichText.IsWidgetFence(lang))
            {
                var badge = lang switch
                {
                    "svg" or "taiye-svg" => "正在绘制矢量示意图…",
                    "taiye-plot" => "正在生成交互函数图像…",
                    "taiye-quiz" => "正在生成交互练习题卡…",
                    "taiye-flashcards" => "正在生成知识闪卡…",
                    "taiye-timeline" => "正在生成交互时间线…",
                    "taiye-calc" => "正在生成实时计算器…",
                    "taiye-table" => "正在生成对比表格…",
                    _ => "正在生成交互组件…"
                };
                var placeholder = Card(Row(8, Icon("spark", 15, Accent), Label(badge, 13, Muted, FontWeight.Medium)), Space.RadiusMd, Subtle);
                placeholder.Padding = new(Space.Md + 2, Space.Md);
                placeholder.BorderBrush = Line;
                placeholder.BorderThickness = new(1);
                tailHost.Content = placeholder;
                return;
            }
            var code = firstNl >= 0 ? body[(firstNl + 1)..] : "";
            if (activeCodeText == null || activeCodeCard == null)
            {
                activeCodeText = RichText.Plain(code);
                activeCodeText.FontFamily = new FontFamily("Consolas, DejaVu Sans Mono, monospace");
                activeCodeText.FontSize = 13.5;
                activeCodeText.LineHeight = 22;
                var scroll = new ScrollViewer
                {
                    Content = activeCodeText,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
                };
                var card = Card(scroll, Space.RadiusMd, Subtle);
                card.Padding = new(Space.Md);
                activeCodeCard = card;
                tailHost.Content = activeCodeCard;
            }
            else
            {
                activeCodeText.Text = code;
            }
            return;
        }

        activeCodeText = null;
        activeCodeCard = null;
        if (tail.StartsWith("$$", StringComparison.Ordinal))
        {
            var draft = RichText.Plain(tail);
            draft.Foreground = Muted;
            tailHost.Content = draft;
            return;
        }
        tailHost.Content = RichText.RenderLine(tail);
    }

    public void Dispose()
    {
        throttle.Stop();
    }
}

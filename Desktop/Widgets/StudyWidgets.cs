using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Taiye.AI;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

// Additional ChatGPT-style Intelligent UI native learning widgets:
// 1. FlashcardsWidget (taiye-flashcards) - interactive flip cards with mastery tracking
// 2. TimelineWidget (taiye-timeline) - interactive clickable step/milestone progression
// 3. CalculatorWidget (taiye-calc) - live slider-driven formula/physics/unit calculator
// 4. TableWidget (taiye-table & GFM tables) - crisp comparison grid with search filter
internal static class StudyWidgets
{
    internal static Control? TryCreateFlashcards(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("cards", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
            var title = Str(root, "title") ?? "知识闪卡";
            var deck = new List<(string Front, string Back, string? Hint)>();
            foreach (var c in arr.EnumerateArray())
            {
                var front = Str(c, "front");
                var back = Str(c, "back");
                if (!string.IsNullOrWhiteSpace(front) && !string.IsNullOrWhiteSpace(back))
                    deck.Add((front, back, Str(c, "hint")));
            }
            if (deck.Count == 0) return null;

            int index = 0;
            bool flipped = false;
            var mastered = new HashSet<int>();

            var counter = Label("", 12.5, Muted, FontWeight.Medium);
            var sideTag = Label("", 11.5, Accent, FontWeight.SemiBold);
            var cardContent = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            var hintText = Label("", 12.5, Muted);
            hintText.TextWrapping = TextWrapping.Wrap;

            var face = Card(Col(Space.Sm, sideTag, cardContent, hintText), Space.RadiusMd, Surface);
            face.MinHeight = 132;
            face.Padding = new(Space.Lg, Space.Md + 2);
            face.BorderBrush = Line;
            face.BorderThickness = new(1);

            Button masterBtn = null!;
            var flipBtn = ButtonOf(face, () => { flipped = !flipped; Refresh(); }, "点击翻转卡片", "FlashcardFlip");
            flipBtn.HorizontalAlignment = HorizontalAlignment.Stretch;
            flipBtn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            flipBtn.Padding = new(0);

            var prevBtn = IconButton("back", "上一张", () => { index = (index - 1 + deck.Count) % deck.Count; flipped = false; Refresh(); }, size: 15);
            var nextBtn = IconButton("right", "下一张", () => { index = (index + 1) % deck.Count; flipped = false; Refresh(); }, size: 15);
            prevBtn.Width = prevBtn.Height = nextBtn.Width = nextBtn.Height = 32;

            masterBtn = ButtonOf(Label("", 12.5, Accent, FontWeight.Medium), () =>
            {
                if (!mastered.Add(index)) mastered.Remove(index);
                Refresh();
            }, "标记已掌握", "FlashcardMaster");
            masterBtn.Background = Selected;
            masterBtn.Height = 32;
            masterBtn.Padding = new(12, 0);

            void Refresh()
            {
                var item = deck[index];
                counter.Text = $"{index + 1} / {deck.Count}  ·  已掌握 {mastered.Count}";
                sideTag.Text = flipped ? "背面 · 答案（点击翻回）" : "正面 · 提问（点击翻转）";
                sideTag.Foreground = flipped ? Palette.Intense : Accent;
                cardContent.Children.Clear();
                foreach (var b in RichText.Blocks(flipped ? item.Back : item.Front)) cardContent.Children.Add(b);
                hintText.Text = !flipped && !string.IsNullOrWhiteSpace(item.Hint) ? "提示：" + item.Hint : "";
                hintText.IsVisible = hintText.Text.Length > 0;
                if (masterBtn?.Content is TextBlock tb) tb.Text = mastered.Contains(index) ? "✓ 已掌握" : "标记已掌握";
            }
            Refresh();

            var header = Cells("*,Auto", "Auto",
                (Row(6, Icon("spark", 14, Accent), Label(title, 13.5, Ink, FontWeight.SemiBold)), 0, 0),
                (counter, 1, 0));
            var controls = Cells("Auto,*,Auto", "Auto",
                (Row(Space.Xs, prevBtn, nextBtn), 0, 0),
                (masterBtn, 2, 0));

            var card = Card(Col(Space.Sm + 2, header, flipBtn, controls), Space.RadiusLg, Subtle);
            card.Name = "FlashcardsWidget";
            card.Padding = new(Space.Md + 2);
            card.BorderBrush = Line;
            card.BorderThickness = new(1);
            return card;
        }
        catch { return null; }
    }

    internal static Control? TryCreateTimeline(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("steps", out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
            var title = Str(root, "title") ?? "阶段路线";
            var steps = new List<(string Badge, string Title, string Detail)>();
            int n = 1;
            foreach (var s in arr.EnumerateArray())
            {
                var st = Str(s, "title");
                if (string.IsNullOrWhiteSpace(st)) continue;
                steps.Add((Str(s, "badge") ?? $"第{n}步", st, Str(s, "detail") ?? ""));
                n++;
            }
            if (steps.Count == 0) return null;

            int active = 0;
            var chips = new WrapPanel { Orientation = Orientation.Horizontal };
            var chipBtns = new List<Button>();
            var detailHost = new StackPanel { Spacing = 6 };
            var detailTitle = Label("", 15, Ink, FontWeight.SemiBold);

            void Refresh()
            {
                for (int i = 0; i < chipBtns.Count; i++)
                {
                    bool sel = i == active;
                    chipBtns[i].Background = sel ? Palette.Action : Surface;
                    ((TextBlock)chipBtns[i].Content!).Foreground = sel ? Palette.OnAction : Ink;
                }
                var cur = steps[active];
                detailTitle.Text = $"{cur.Badge} · {cur.Title}";
                detailHost.Children.Clear();
                if (cur.Detail.Length > 0)
                    foreach (var b in RichText.Blocks(cur.Detail)) detailHost.Children.Add(b);
            }

            for (int i = 0; i < steps.Count; i++)
            {
                int idx = i;
                var btn = ButtonOf(Label(steps[i].Badge, 12.5, Ink, FontWeight.Medium), () => { active = idx; Refresh(); });
                btn.Padding = new(10, 5);
                btn.Margin = new(0, 0, 6, 6);
                btn.BorderThickness = new(1);
                btn.BorderBrush = Line;
                chipBtns.Add(btn);
                chips.Children.Add(btn);
            }

            var prev = ButtonOf(Label("上一步", 12.5, Muted), () => { if (active > 0) { active--; Refresh(); } });
            var next = ButtonOf(Label("下一步", 12.5, Accent, FontWeight.Medium), () => { if (active < steps.Count - 1) { active++; Refresh(); } });
            next.Background = Selected;
            prev.Padding = next.Padding = new(10, 5);

            Refresh();

            var detailCard = Card(Col(Space.Sm, detailTitle, detailHost), Space.RadiusMd, Surface);
            detailCard.Padding = new(Space.Md + 2);
            detailCard.BorderBrush = Line;
            detailCard.BorderThickness = new(1);

            var card = Card(Col(Space.Sm,
                Row(6, Icon("steps", 15, Accent), Label(title, 13.5, Ink, FontWeight.SemiBold)),
                chips,
                detailCard,
                Row(Space.Sm, prev, next)), Space.RadiusLg, Subtle);
            card.Name = "TimelineWidget";
            card.Padding = new(Space.Md + 2);
            card.BorderBrush = Line;
            card.BorderThickness = new(1);
            return card;
        }
        catch { return null; }
    }

    internal static Control? TryCreateCalculator(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("params", out var pArr) || pArr.ValueKind != JsonValueKind.Array) return null;
            if (!root.TryGetProperty("outputs", out var oArr) || oArr.ValueKind != JsonValueKind.Array) return null;
            var title = Str(root, "title") ?? "交互计算器";

            var vars = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            var sliders = Col(Space.Sm);
            var outputs = new List<(string Label, MathExpr Expr, string Unit, TextBlock ValueText)>();

            void Recalc()
            {
                foreach (var (_, expr, unit, text) in outputs)
                {
                    double v = expr.Evaluate(vars);
                    text.Text = double.IsFinite(v)
                        ? (Math.Abs(v) >= 1000 || (Math.Abs(v) > 0 && Math.Abs(v) < 0.001) ? $"{v:G5}" : $"{v:0.###}") + (unit.Length > 0 ? " " + unit : "")
                        : "—";
                }
            }

            foreach (var p in pArr.EnumerateArray())
            {
                var name = Str(p, "name");
                if (string.IsNullOrWhiteSpace(name)) continue;
                double min = Num(p, "min", 0);
                double max = Num(p, "max", 100);
                if (max <= min) max = min + 10;
                double step = Math.Max(0.01, Num(p, "step", (max - min) / 100.0));
                double val = Math.Clamp(Num(p, "value", (min + max) / 2.0), min, max);
                vars[name] = val;

                var vText = Label(val.ToString("G4"), 12.5, Accent, FontWeight.SemiBold);
                vText.MinWidth = 48;
                vText.HorizontalAlignment = HorizontalAlignment.Right;
                var slider = new Slider
                {
                    Minimum = min, Maximum = max, Value = val,
                    SmallChange = step, LargeChange = step * 5,
                    TickFrequency = step, IsSnapToTickEnabled = true
                };
                slider.PropertyChanged += (_, e) =>
                {
                    if (e.Property != Slider.ValueProperty) return;
                    double v = Math.Round(slider.Value, 4);
                    vars[name] = v;
                    vText.Text = v.ToString("G4");
                    Recalc();
                };
                var lbl = Label(Str(p, "label") ?? name, 13, Ink);
                lbl.MinWidth = 96;
                sliders.Children.Add(Cells("Auto,*,Auto", "Auto", (lbl, 0, 0), (slider, 1, 0), (vText, 2, 0)));
            }
            if (vars.Count == 0) return null;

            var outWrap = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var o in oArr.EnumerateArray())
            {
                var exprText = Str(o, "expr");
                if (string.IsNullOrWhiteSpace(exprText)) continue;
                var expr = MathExpr.TryParse(exprText);
                if (expr == null) continue;
                var valBlock = Label("", 18, Accent, FontWeight.Bold);
                var tile = Card(Col(2, Label(Str(o, "label") ?? exprText, 12, Muted), valBlock), Space.RadiusMd, Surface);
                tile.Padding = new(Space.Md + 2, Space.Sm + 2);
                tile.Margin = new(0, 0, Space.Sm, Space.Sm);
                tile.BorderBrush = Line;
                tile.BorderThickness = new(1);
                tile.MinWidth = 136;
                outWrap.Children.Add(tile);
                outputs.Add((Str(o, "label") ?? exprText, expr, Str(o, "unit") ?? "", valBlock));
            }
            if (outputs.Count == 0) return null;
            Recalc();

            var card = Card(Col(Space.Md,
                Row(6, Icon("math", 15, Accent), Label(title, 13.5, Ink, FontWeight.SemiBold)),
                sliders,
                outWrap), Space.RadiusLg, Subtle);
            card.Name = "CalculatorWidget";
            card.Padding = new(Space.Md + 2);
            card.BorderBrush = Line;
            card.BorderThickness = new(1);
            return card;
        }
        catch { return null; }
    }

    internal static Control? TryCreateTable(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("columns", out var cArr) || cArr.ValueKind != JsonValueKind.Array) return null;
            if (!root.TryGetProperty("rows", out var rArr) || rArr.ValueKind != JsonValueKind.Array) return null;
            var title = Str(root, "title");
            var cols = cArr.EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
            if (cols.Length == 0) return null;
            var rows = new List<string[]>();
            foreach (var r in rArr.EnumerateArray())
            {
                if (r.ValueKind != JsonValueKind.Array) continue;
                rows.Add(r.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? "" : x.ToString()).ToArray());
            }
            return BuildTable(title, cols, rows, filterable: rows.Count >= 3);
        }
        catch { return null; }
    }

    internal static Control BuildTable(string? title, string[] cols, List<string[]> rows, bool filterable = false)
    {
        var gridHost = new ContentControl();
        var filterBox = new TextBox
        {
            Watermark = "筛选表格内容…",
            CornerRadius = new(8),
            MinHeight = 32,
            FontSize = 13,
            Width = 160
        };

        void RenderRows(string query)
        {
            var filtered = string.IsNullOrWhiteSpace(query)
                ? rows
                : rows.Where(r => r.Any(cell => cell.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();
            var grid = new Grid();
            for (int c = 0; c < cols.Length; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (int r = 0; r < filtered.Count; r++)
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

            for (int c = 0; c < cols.Length; c++)
            {
                var cell = new Border
                {
                    Background = Selected,
                    Padding = new(10, 8),
                    BorderBrush = Line,
                    BorderThickness = new(0, 0, c < cols.Length - 1 ? 1 : 0, 1),
                    Child = Label(cols[c], 13, Accent, FontWeight.SemiBold)
                };
                Grid.SetRow(cell, 0); Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
            for (int r = 0; r < filtered.Count; r++)
            {
                var rowBg = r % 2 == 1 ? Subtle : Surface;
                for (int c = 0; c < cols.Length; c++)
                {
                    var val = c < filtered[r].Length ? filtered[r][c] : "";
                    var cellText = RichText.RenderLine(val);
                    cellText.FontSize = 13.5;
                    if (!double.IsNaN(cellText.LineHeight)) cellText.LineHeight = 21;
                    var cell = new Border
                    {
                        Background = rowBg,
                        Padding = new(10, 7),
                        BorderBrush = Line,
                        BorderThickness = new(0, 0, c < cols.Length - 1 ? 1 : 0, r < filtered.Count - 1 ? 1 : 0),
                        Child = cellText
                    };
                    Grid.SetRow(cell, r + 1); Grid.SetColumn(cell, c);
                    grid.Children.Add(cell);
                }
            }
            var wrap = Card(grid, Space.RadiusMd, Surface);
            wrap.ClipToBounds = true;
            wrap.BorderBrush = Line;
            wrap.BorderThickness = new(1);
            gridHost.Content = wrap;
        }

        RenderRows("");
        filterBox.TextChanged += (_, _) => RenderRows(filterBox.Text?.Trim() ?? "");

        var stack = Col(Space.Sm);
        if (!string.IsNullOrWhiteSpace(title) || filterable)
        {
            var hdr = Cells("*,Auto", "Auto",
                (Row(6, Icon("steps", 14, Accent), Label(title ?? "对比表", 13.5, Ink, FontWeight.SemiBold)), 0, 0));
            if (filterable) { Grid.SetColumn(filterBox, 1); hdr.Children.Add(filterBox); }
            stack.Children.Add(hdr);
        }
        stack.Children.Add(gridHost);
        var card = Card(stack, Space.RadiusLg, Subtle);
        card.Name = "TableWidget";
        card.Padding = new(Space.Md);
        card.BorderBrush = Line;
        card.BorderThickness = new(1);
        return card;
    }

    private static string? Str(JsonElement el, string name) => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static double Num(JsonElement el, string name, double fallback) => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var n) ? n : fallback;
}

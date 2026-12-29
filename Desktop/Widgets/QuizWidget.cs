using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using static Taiye.Desktop.Ui;

namespace Taiye.Desktop;

// Dual-mode Interactive Quiz & Grading Card:
// 1. mode="fixed": Instant local grading (exact/alias/option/numeric/fraction tolerance) + step-by-step explanation.
// 2. mode="ai": User types derivation (or attaches photo) and clicks "提交给 AI 批改" for deep AI checking.
internal static class QuizWidget
{
    internal sealed record AiCheckRequest(string QuestionPrompt, string StudentAnswer, string? GradingHint, bool IncludeCurrentAttachment);

    private sealed record QuizQuestion(
        string Id, string Type, string Mode, string Prompt,
        string[] Options, string Answer, string[] Aliases, double? Tolerance,
        string Explanation, string? GradingHint);

    internal static Control? TryCreate(string json, Action<AiCheckRequest>? onAiCheck = null)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("questions", out var qArr) || qArr.ValueKind != JsonValueKind.Array) return null;

            string title = Str(root, "title") ?? "随堂练习";
            var questions = new List<QuizQuestion>();
            int idx = 1;
            foreach (var q in qArr.EnumerateArray())
            {
                var prompt = Str(q, "prompt");
                if (string.IsNullOrWhiteSpace(prompt)) continue;
                var type = (Str(q, "type") ?? "single").ToLowerInvariant();
                var answer = Str(q, "answer") ?? "";
                var mode = (Str(q, "mode") ?? (type == "open" || answer.Length == 0 ? "ai" : "fixed")).ToLowerInvariant();
                var options = StrArray(q, "options");
                var aliases = StrArray(q, "aliases");
                double? tol = q.TryGetProperty("tolerance", out var tv) && tv.ValueKind == JsonValueKind.Number && tv.TryGetDouble(out var td) ? td : null;
                questions.Add(new(
                    Str(q, "id") ?? $"q{idx}", type, mode, prompt,
                    options, answer, aliases, tol,
                    Str(q, "explanation") ?? "", Str(q, "gradingHint")));
                idx++;
            }
            if (questions.Count == 0) return null;

            var scoreLabel = Label("", 12.5, Accent, FontWeight.SemiBold);
            var results = new Dictionary<string, bool>();
            void UpdateScore()
            {
                int fixedCount = questions.Count(q => q.Mode == "fixed");
                if (fixedCount == 0) { scoreLabel.IsVisible = false; return; }
                scoreLabel.IsVisible = true;
                int right = results.Values.Count(v => v);
                scoreLabel.Text = results.Count == 0 ? $"共 {questions.Count} 题" : $"本地核对 {right} / {fixedCount} 正确";
            }
            UpdateScore();

            var body = Col(Space.Md);
            for (int i = 0; i < questions.Count; i++)
            {
                var q = questions[i];
                body.Children.Add(BuildQuestionCard(i + 1, q, ok =>
                {
                    results[q.Id] = ok;
                    UpdateScore();
                }, onAiCheck));
            }

            var header = Cells("*,Auto", "Auto",
                (Row(6, Icon("edit", 15, Accent), Label(title, 14, Ink, FontWeight.SemiBold)), 0, 0),
                (scoreLabel, 1, 0));

            var card = Card(Col(Space.Md, header, body), Space.RadiusLg, Subtle);
            card.Name = "QuizWidget";
            card.Padding = new(Space.Md + 2);
            card.BorderBrush = Line;
            card.BorderThickness = new(1);
            return card;
        }
        catch { return null; }
    }

    private static Control BuildQuestionCard(int number, QuizQuestion q, Action<bool> onGraded, Action<AiCheckRequest>? onAiCheck)
    {
        var modeBadgeText = q.Mode == "fixed" ? "即时核对" : "AI 批改";
        var modeBadge = Card(Label(modeBadgeText, 11.5, q.Mode == "fixed" ? Accent : Muted, FontWeight.Medium), 6, q.Mode == "fixed" ? Selected : Subtle);
        modeBadge.Padding = new(7, 2);

        var promptBlocks = Col(4);
        foreach (var b in RichText.Blocks($"{number}. {q.Prompt}")) promptBlocks.Children.Add(b);
        var qHeader = Cells("*,Auto", "Auto", (promptBlocks, 0, 0), (modeBadge, 1, 0));

        var feedback = Label("", 13, Accent, FontWeight.Medium);
        feedback.TextWrapping = TextWrapping.Wrap;
        feedback.IsVisible = false;

        var explainBox = Col(4);
        if (q.Explanation.Length > 0)
            foreach (var b in RichText.Blocks("**解析：**" + q.Explanation)) explainBox.Children.Add(b);
        var explainCard = Card(explainBox, Space.RadiusSm, Subtle);
        explainCard.Name = $"QuizExplain:{q.Id}";
        explainCard.Padding = new(Space.Md, Space.Sm);
        explainCard.IsVisible = false;

        var items = Col(Space.Sm, qHeader);

        void ShowFixedResult(bool correct)
        {
            feedback.IsVisible = true;
            feedback.Foreground = correct ? Accent : Palette.Danger;
            feedback.Text = correct ? "✓ 回答正确！" : $"✗ 回答有误 · 参考答案：{q.Answer}";
            if (q.Explanation.Length > 0) explainCard.IsVisible = true;
            onGraded(correct);
        }

        if (q.Type is "single" or "multi" && q.Options.Length > 0)
        {
            var chosen = new HashSet<int>();
            var optionButtons = new List<Button>();
            var optStack = Col(6);

            void RefreshOptions()
            {
                for (int i = 0; i < optionButtons.Count; i++)
                {
                    bool sel = chosen.Contains(i);
                    optionButtons[i].Background = sel ? Selected : Surface;
                    optionButtons[i].BorderBrush = sel ? Palette.Accent : Line;
                }
            }

            for (int i = 0; i < q.Options.Length; i++)
            {
                int optIdx = i;
                string letter = ((char)('A' + i)).ToString();
                var optBlocks = Col(2);
                foreach (var b in RichText.Blocks(q.Options[i])) optBlocks.Children.Add(b);
                var letterBadge = Card(Label(letter, 12, Accent, FontWeight.SemiBold).Center(), 10, Selected);
                letterBadge.Width = letterBadge.Height = 22;
                letterBadge.Margin = new(0, 1, 10, 0);
                var row = Cells("Auto,*", "Auto", (letterBadge, 0, 0), (optBlocks, 1, 0));
                var btn = ButtonOf(row, () =>
                {
                    if (q.Type == "single") { chosen.Clear(); chosen.Add(optIdx); }
                    else if (!chosen.Add(optIdx)) chosen.Remove(optIdx);
                    RefreshOptions();
                    if (q.Type == "single" && q.Mode == "fixed")
                        ShowFixedResult(MatchesChoice(q, chosen));
                }, id: $"QuizOpt:{q.Id}:{optIdx}");
                btn.HorizontalAlignment = HorizontalAlignment.Stretch;
                btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                btn.Padding = new(10, 8);
                btn.Background = Surface;
                btn.BorderThickness = new(1);
                btn.BorderBrush = Line;
                optionButtons.Add(btn);
                optStack.Children.Add(btn);
            }
            items.Children.Add(optStack);

            if (q.Type == "multi" || q.Mode == "ai")
            {
                var submit = ButtonOf(Label(q.Mode == "fixed" ? "核对答案" : "提交给 AI 批改", 13, Palette.OnAction, FontWeight.Medium), () =>
                {
                    if (chosen.Count == 0) { feedback.IsVisible = true; feedback.Foreground = Muted; feedback.Text = "请先选择选项"; return; }
                    if (q.Mode == "fixed") ShowFixedResult(MatchesChoice(q, chosen));
                    else
                    {
                        var ans = string.Join(", ", chosen.Order().Select(i => $"{(char)('A' + i)}. {q.Options[i]}"));
                        onAiCheck?.Invoke(new AiCheckRequest(q.Prompt, ans, q.GradingHint, false));
                    }
                }, id: $"QuizSubmit:{q.Id}");
                submit.Background = Palette.Action;
                submit.Classes.Remove("action");
                submit.HorizontalAlignment = HorizontalAlignment.Left;
                submit.Padding = new(14, 7);
                items.Children.Add(submit);
            }
        }
        else
        {
            // Fill-in-the-blank or Open-ended proof/solution
            bool multiline = q.Type == "open" || q.Mode == "ai";
            var input = new TextBox
            {
                Name = $"QuizInput:{q.Id}",
                Watermark = q.Mode == "fixed" ? "输入你的答案（按 Enter 核对）" : "输入解题步骤或思路，提交给 AI 批改…",
                AcceptsReturn = multiline,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = multiline ? 74 : Space.ControlHeight,
                CornerRadius = new(Space.RadiusSm)
            };
            var checkBtn = ButtonOf(Label(q.Mode == "fixed" ? "核对答案" : "提交给 AI 批改", 13, Palette.OnAction, FontWeight.Medium), RunCheck, id: $"QuizSubmit:{q.Id}");
            checkBtn.Background = Palette.Action;
            checkBtn.Classes.Remove("action");
            checkBtn.Padding = new(14, 0);
            checkBtn.Height = 36;

            void RunCheck()
            {
                var text = input.Text?.Trim() ?? "";
                if (text.Length == 0)
                {
                    feedback.IsVisible = true; feedback.Foreground = Muted; feedback.Text = "请先输入答案";
                    return;
                }
                if (q.Mode == "fixed")
                {
                    ShowFixedResult(MatchesText(q, text));
                }
                else
                {
                    feedback.IsVisible = true; feedback.Foreground = Accent; feedback.Text = "已提交给 AI 进行批改…";
                    onAiCheck?.Invoke(new AiCheckRequest(q.Prompt, text, q.GradingHint, IncludeCurrentAttachment: false));
                }
            }

            if (!multiline)
                input.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; RunCheck(); } };

            if (multiline)
            {
                var actionRow = Row(Space.Sm, checkBtn);
                if (onAiCheck != null)
                {
                    var photoCheck = ButtonOf(Row(5, Icon("photo", 14, Accent), Label("附当前图片给 AI 批改", 12.5, Accent)), () =>
                    {
                        var text = input.Text?.Trim() ?? "";
                        feedback.IsVisible = true; feedback.Foreground = Accent; feedback.Text = "已携带当前图片提交给 AI 批改…";
                        onAiCheck.Invoke(new AiCheckRequest(q.Prompt, text.Length > 0 ? text : "（见附带手写解答图片）", q.GradingHint, IncludeCurrentAttachment: true));
                    });
                    photoCheck.Background = Selected;
                    photoCheck.Height = 36;
                    photoCheck.Padding = new(12, 0);
                    actionRow.Children.Add(photoCheck);
                }
                items.Children.Add(input);
                items.Children.Add(actionRow);
            }
            else
            {
                checkBtn.Height = Space.ControlHeight;
                checkBtn.Margin = new(Space.Sm, 0, 0, 0);
                items.Children.Add(Cells("*,Auto", "Auto", (input, 0, 0), (checkBtn, 1, 0)));
            }
        }

        items.Children.Add(feedback);
        items.Children.Add(explainCard);

        var card = Card(items, Space.RadiusMd, Surface);
        card.Padding = new(Space.Md);
        card.BorderBrush = Line;
        card.BorderThickness = new(1);
        return card;
    }

    private static bool MatchesText(QuizQuestion q, string student)
    {
        var normStudent = Normalize(student);
        var candidates = q.Aliases.Prepend(q.Answer).Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
        foreach (var cand in candidates)
        {
            if (normStudent == Normalize(cand)) return true;
            if (TryParseNumber(normStudent, out var sv) && TryParseNumber(Normalize(cand), out var cv))
            {
                double tol = q.Tolerance ?? 1e-6;
                if (Math.Abs(sv - cv) <= tol) return true;
            }
        }
        return false;
    }

    private static bool MatchesChoice(QuizQuestion q, HashSet<int> chosen)
    {
        if (q.Type == "single")
        {
            int idx = chosen.Single();
            string letter = ((char)('A' + idx)).ToString();
            string text = q.Options[idx];
            return MatchesText(q, letter) || MatchesText(q, text);
        }
        var expected = q.Answer.Split([',', '，', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(Normalize).ToHashSet();
        var pickedLetters = chosen.Select(i => ((char)('a' + i)).ToString()).ToHashSet();
        var pickedTexts = chosen.Select(i => Normalize(q.Options[i])).ToHashSet();
        return expected.SetEquals(pickedLetters) || expected.SetEquals(pickedTexts);
    }

    private static string Normalize(string s) =>
        s.Trim().ToLowerInvariant()
            .Replace(" ", "").Replace("，", ",").Replace("。", ".").Replace("−", "-").Replace("$", "");

    private static bool TryParseNumber(string s, out double value)
    {
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return true;
        var frac = s.Split('/');
        if (frac.Length == 2 &&
            double.TryParse(frac[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) &&
            double.TryParse(frac[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b) &&
            Math.Abs(b) > 1e-12)
        {
            value = a / b;
            return true;
        }
        value = 0;
        return false;
    }

    private static string? Str(JsonElement el, string name) => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static string[] StrArray(JsonElement el, string name)
    {
        if (!el.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return [];
        var list = new List<string>();
        foreach (var item in v.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } s) list.Add(s);
        return list.ToArray();
    }
}

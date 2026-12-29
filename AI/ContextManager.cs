using System.Text;

namespace Taiye.AI;

public readonly record struct TokenUsage(int PromptTokens, int CompletionTokens, int TotalTokens, bool Estimated = false);

// Context window governance: estimates tokens, drops heavy historical images beyond recent window,
// and compacts older turns into a concise recap so long study sessions stay fast and within token limits.
public static class ContextManager
{
    public const int DefaultBudgetTokens = 28_000;
    private const int RecentTurnsKeptFull = 6;

    public static int EstimateTextTokens(string? text)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        int cjk = 0, other = 0;
        foreach (char c in text)
        {
            if (c is >= '\u4E00' and <= '\u9FFF' or >= '\u3000' and <= '\u303F' or >= '\uFF00' and <= '\uFFEF')
                cjk++;
            else
                other++;
        }
        return (int)Math.Ceiling(cjk / 1.45 + other / 3.8);
    }

    public static int EstimateTurnTokens(Turn turn) =>
        EstimateTextTokens(turn.Text) + turn.AllImages().Count * 850 + 6;

    public static int EstimateTotalTokens(IReadOnlyList<Turn> turns) =>
        turns.Sum(EstimateTurnTokens);

    public static (List<Turn> Turns, bool Compacted, int EstimatedPromptTokens) Compact(
        IReadOnlyList<Turn> turns,
        int budgetTokens = DefaultBudgetTokens)
    {
        if (turns.Count <= 2)
        {
            var copy = turns.ToList();
            return (copy, false, EstimateTotalTokens(copy));
        }

        bool hasSystem = turns[0].Role.Equals("system", StringComparison.OrdinalIgnoreCase);
        int bodyStart = hasSystem ? 1 : 0;
        var result = new List<Turn>(turns.Count);
        if (hasSystem) result.Add(turns[0]);

        int recentStart = Math.Max(bodyStart, turns.Count - RecentTurnsKeptFull);
        bool compacted = false;

        // First pass: strip heavy base64 image payloads from older turns outside the recent window.
        var older = new List<Turn>();
        for (int i = bodyStart; i < recentStart; i++)
        {
            var t = turns[i];
            if (t.AllImages().Count > 0)
            {
                compacted = true;
                var note = t.Text.Contains("[前文已附图片]", StringComparison.Ordinal)
                    ? t.Text
                    : (string.IsNullOrWhiteSpace(t.Text) ? "[前文已附图片]" : t.Text + "\n[前文已附图片]");
                older.Add(new Turn(t.Role, note));
            }
            else
            {
                older.Add(t);
            }
        }
        var recent = turns.Skip(recentStart).ToList();

        int currentTokens = (hasSystem ? EstimateTurnTokens(turns[0]) : 0) +
                            older.Sum(EstimateTurnTokens) +
                            recent.Sum(EstimateTurnTokens);

        if (currentTokens <= budgetTokens || older.Count == 0)
        {
            result.AddRange(older);
            result.AddRange(recent);
            return (result, compacted, currentTokens);
        }

        // Second pass: condense oldest turns into a structured recap until within budget.
        compacted = true;
        var recap = new StringBuilder();
        recap.AppendLine("【早期对话压缩摘要（为节省上下文空间，已自动归并较早轮次）】");
        int keepFrom = older.Count;
        for (int i = 0; i < older.Count; i++)
        {
            var t = older[i];
            string role = t.Role.Equals("user", StringComparison.OrdinalIgnoreCase) ? "学生" : "助手";
            string snippet = Collapse(t.Text, 180);
            recap.AppendLine($"- {role}：{snippet}");
            int remainingOlderTokens = older.Skip(i + 1).Sum(EstimateTurnTokens);
            int projected = (hasSystem ? EstimateTurnTokens(turns[0]) : 0) +
                            EstimateTextTokens(recap.ToString()) +
                            remainingOlderTokens +
                            recent.Sum(EstimateTurnTokens);
            if (projected <= budgetTokens)
            {
                keepFrom = i + 1;
                break;
            }
        }

        if (hasSystem)
            result[0] = result[0] with { Text = result[0].Text + "\n\n" + recap.ToString().TrimEnd() };
        else
            result.Add(new Turn("system", recap.ToString().TrimEnd()));

        for (int i = keepFrom; i < older.Count; i++)
            result.Add(older[i]);
        result.AddRange(recent);
        return (result, true, EstimateTotalTokens(result));
    }

    private static string Collapse(string text, int maxLen)
    {
        var oneLine = string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return oneLine.Length <= maxLen ? oneLine : oneLine[..maxLen] + "…";
    }
}

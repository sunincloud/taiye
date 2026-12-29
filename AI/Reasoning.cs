namespace Taiye.AI;

// The wire values stay separate from labels, and an unset field always means the service default.
public sealed record ReasoningChoice(string Id, string Label);
public sealed record ReasoningSelection(string? Level = null, int? Budget = null, string? Mode = null)
{
    public bool IsDefault => Level == null && Budget == null && Mode == null;
}

public sealed record BudgetRange(int Minimum, int Maximum, int Step, int? Default, string Parameter)
{
    public bool Contains(int value) => value >= Minimum && value <= Maximum && (value - Minimum) % Step == 0;
}

public sealed record ReasoningProfile
{
    public static readonly ReasoningProfile Unknown = new();
    public ReasoningChoice[] Levels { get; init; } = [];
    public string? DefaultLevel { get; init; }
    public string LevelParameter { get; init; } = "reasoning_effort";
    public BudgetRange? Budget { get; init; }
    public ReasoningChoice[] Modes { get; init; } = [];
    public string? ModeParameter { get; init; }
    public bool? Supported { get; init; }
    public bool HasOptions => Levels.Length != 0 || Budget != null || Modes.Length != 0;

    public ReasoningSelection Validate(ReasoningSelection? selected)
    {
        if (selected is null) return new();
        var mode = Modes.Any(m => m.Id == selected.Mode) ? selected.Mode : null;
        if (mode == "disabled" && ModeParameter == "thinking.type") return new(Mode: mode);
        if (selected.Budget is int budget && Budget?.Contains(budget) == true)
            return new(Budget: budget, Mode: mode);
        var level = Levels.Any(l => l.Id == selected.Level) ? selected.Level : null;
        if (level=="off" && ModeParameter=="thinking.type") mode=null;
        return new(Level: level, Mode: mode);
    }

    public string Describe(ReasoningSelection? selected)
    {
        var value = Validate(selected);
        int? effectiveBudget = value.Budget ?? Budget?.Default ?? Budget?.Minimum;
        string? effectiveLevel = value.Level ?? DefaultLevel ?? (Levels.Length > 0 ? Levels[0].Id : null);
        var label = effectiveBudget is int count ? $"{count:N0} tokens"
            : Levels.FirstOrDefault(l => l.Id == effectiveLevel)?.Label;
        var mode = Modes.FirstOrDefault(m => m.Id == value.Mode)?.Label;
        if (label != null && mode != null) return $"{label} · {mode}";
        return label ?? mode ?? "标准";
    }

    public static string LabelFor(string value) => value switch
    {
        "none" or "off" or "disabled" => "关闭", "enabled" => "开启", "auto" => "自动",
        "default" => "默认", "minimal" => "最低", "low" => "低", "medium" => "中",
        "high" => "高", "xhigh" => "极高", "max" => "最高", "fast" => "快速",
        "priority" => "优先", "flex" => "灵活", _ => value
    };

    internal void Apply(Dictionary<string, object> body, Provider provider, ReasoningSelection selection)
    {
        var value = Validate(selection);
        if (value.IsDefault) return;
        if (value.Mode != null && ModeParameter != null)
            Write(body, ModeParameter, value.Mode);
        if (value.Budget is int tokens && Budget != null)
            Write(body, Budget.Parameter, tokens);
        if (value.Level != null)
        {
            if (provider == Provider.DeepSeek && value.Level == "off")
                Write(body, "thinking.type", "disabled");
            else
            {
                if (provider == Provider.DeepSeek) Write(body, "thinking.type", "enabled");
                Write(body, LevelParameter, value.Level);
            }
        }
    }

    // Only the adapter's allow-listed parameter paths reach the request, never arbitrary metadata keys.
    private static void Write(Dictionary<string, object> body, string path, object value)
    {
        var parts = path.Split('.');
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (!body.TryGetValue(parts[i], out var child))
                body[parts[i]] = child = new Dictionary<string, object>();
            body = (Dictionary<string, object>)child;
        }
        body[parts[^1]] = value;
    }
}

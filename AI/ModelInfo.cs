using System.Text.Json;

namespace Taiye.AI;

public sealed record ModelInfo(string Id, ReasoningProfile Profile)
{
    public ModelInfo(string id) : this(id, ReasoningProfile.Unknown) { }
    public string[]? Levels => Profile.Levels.Length == 0 ? null : Profile.Levels.Select(l => l.Id).ToArray();
    public string? DefaultLevel => Profile.DefaultLevel;
    public bool? SupportsEffort => Profile.Supported;

    public static bool IsLevel(string value) =>
        value.Length is > 0 and <= 64 && value.All(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.');

    private static JsonElement Get(JsonElement value, string field) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(field, out var result) ? result : default;

    private static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Number(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    private static ReasoningChoice[] Choices(params JsonElement[] fields)
    {
        var values = fields.FirstOrDefault(v => v.ValueKind == JsonValueKind.Array);
        if (values.ValueKind != JsonValueKind.Array) return [];
        var list = new List<ReasoningChoice>();
        foreach (var value in values.EnumerateArray())
        {
            var id = (Text(value) ?? Text(Get(value,"value")) ?? Text(Get(value,"id")))?.Trim();
            if (id == null || !IsLevel(id)) continue;
            var label = Text(Get(value,"label"))?.Trim();
            list.Add(new(id, !string.IsNullOrEmpty(label) && label.Length <= 40 ? label : ReasoningProfile.LabelFor(id)));
        }
        return list.DistinctBy(c => c.Id).ToArray();
    }

    private static BudgetRange? Range(JsonElement config, string field, Provider provider)
    {
        var lower = Number(Get(config, "min")) ?? Number(Get(config,"minimum")) ?? Number(Get(config,"min_tokens"));
        var upper = Number(Get(config, "max")) ?? Number(Get(config,"maximum")) ?? Number(Get(config,"max_tokens"));
        var step = Number(Get(config, "step")) ?? 1;
        if (lower is not >= 0 || upper is not > 0 || upper <= lower || step <= 0 || step > upper-lower) return null;
        var parameter = Text(Get(config,"parameter")) ?? field;
        if (provider == Provider.Gemini && parameter == "thinking_budget")
            parameter = "extra_body.google.thinking_config.thinking_budget";
        if (parameter is not ("thinking_budget" or "reasoning_budget" or "reasoning.max_tokens" or
            "thinking.budget_tokens" or "extra_body.google.thinking_config.thinking_budget")) return null;
        var range = new BudgetRange(lower.Value, upper.Value, step, null, parameter);
        var initial = Number(Get(config,"default")) ?? Number(Get(config,"default_tokens"));
        return initial is int value && range.Contains(value) ? range with { Default = value } : range;
    }

    internal static ModelInfo FromJson(string id, JsonElement item, Provider provider)
    {
        var capabilities = Get(item,"capabilities");
        var reasoning = Get(item,"reasoning");
        if (reasoning.ValueKind==JsonValueKind.Undefined) reasoning=Get(capabilities,"reasoning");
        var thinking = Get(item,"thinking");
        var effort = Get(item,"effort");
        var wire = Get(item,"reasoning_effort");
        var nested = Get(capabilities,"reasoning_effort");
        var parameters = Get(item,"supported_parameters");
        var flag = new[] { wire, nested, Get(item,"supports_reasoning"), Get(capabilities,"reasoning"), thinking,
            Get(reasoning,"supported"), Get(capabilities,"thinking") }
            .FirstOrDefault(v => v.ValueKind is JsonValueKind.True or JsonValueKind.False);
        bool? supported = flag.ValueKind == JsonValueKind.Undefined ? null : flag.GetBoolean();
        if (supported == false) return new(id, new ReasoningProfile { Supported = false });

        var levels = Choices(Get(effort,"supported_levels"),Get(wire,"supported_levels"),Get(nested,"supported_levels"),
            Get(item,"supported_reasoning_efforts"),Get(item,"reasoning_effort_levels"),Get(item,"supported_reasoning_effort"),
            Get(capabilities,"reasoning_effort_levels"),Get(reasoning,"supported_levels"),Get(Get(reasoning,"effort"),"supported_levels"),
            Get(reasoning,"effort_levels"),Get(wire,"levels"),Get(nested,"levels"),Get(item,"supported_reasoning_effort_levels"),
            Get(capabilities,"supported_reasoning_efforts"),
            Get(reasoning,"levels"),Get(wire,"enum"),Get(nested,"enum"),wire,nested);
        var thinkingLevels = Choices(Get(item,"thinking_levels"),Get(thinking,"supported_levels"),Get(thinking,"levels"));
        var useThinking = levels.Length==0 && thinkingLevels.Length>0;
        if(useThinking) levels=thinkingLevels;
        var defaultLevel = new[] { Get(effort,"default_level"),Get(effort,"default"),Get(wire,"default"),Get(nested,"default"),
            Get(reasoning,"default"),Get(item,"default_reasoning_effort"),Get(thinking,"default_level") }.Select(Text).FirstOrDefault(s=>s!=null);
        var param = Text(Get(wire,"parameter")) ?? Text(Get(reasoning,"parameter")) ??
            (useThinking ? "thinking_level" : "reasoning_effort");
        if (param is not ("reasoning_effort" or "reasoning.effort" or "thinking_level")) levels = [];
        if (provider == Provider.Gemini && param == "thinking_level") param = "extra_body.google.thinking_config.thinking_level";

        var budget = Range(Get(item,"reasoning_budget"),"reasoning_budget",provider)
            ?? Range(Get(item,"thinking_budget"),"thinking_budget",provider)
            ?? Range(Get(capabilities,"reasoning_budget"),"reasoning_budget",provider)
            ?? Range(Get(capabilities,"thinking_budget"),"thinking_budget",provider)
            ?? Range(Get(reasoning,"budget"),"reasoning_budget",provider)
            ?? Range(Get(thinking,"budget"),"thinking_budget",provider)
            ?? Range(Get(reasoning,"budget_range"),"reasoning_budget",provider)
            ?? Range(Get(thinking,"budget_range"),"thinking_budget",provider)
            ?? Range(Get(item,"budget"),"",provider);
        var modes = Choices(Get(item,"supported_reasoning_modes"),Get(item,"reasoning_modes"),Get(reasoning,"modes"),
            Get(capabilities,"reasoning_modes"),Get(Get(item,"reasoning_mode"),"supported_values"));
        string? modeParam = modes.Length>0 ? Text(Get(reasoning,"mode_parameter")) ?? "reasoning_mode" : null;
        if (modes.Length==0)
        {
            modes = Choices(Get(item,"supported_thinking_modes"),Get(item,"thinking_modes"),Get(thinking,"modes"),Get(Get(item,"thinking_mode"),"supported_values"));
            if (modes.Length>0) modeParam = Text(Get(thinking,"mode_parameter")) ?? "thinking_mode";
        }
        if (modes.Length==0)
        {
            modes = Choices(Get(item,"supported_service_tiers"),Get(item,"service_tiers"),Get(capabilities,"service_tiers"),Get(Get(item,"service_tier"),"supported_values"));
            if (modes.Length>0) modeParam="service_tier";
        }
        if (modeParam is not ("service_tier" or "thinking_mode" or "thinking.type" or "reasoning_mode"))
        {
            modes = [];
            modeParam = null;
        }
        if (provider == Provider.DeepSeek && levels.Length>0 && !levels.Any(c=>c.Id=="off"))
            levels = [new("off","关闭"), ..levels];

        if (parameters.ValueKind==JsonValueKind.Array && supported==null)
            supported=parameters.EnumerateArray().Any(p=>Text(p) is "reasoning_effort" or "reasoning" or "thinking_budget" or "reasoning_budget");
        return new(id, new ReasoningProfile
        {
            Levels=levels, LevelParameter=param, DefaultLevel=levels.Any(l=>l.Id==defaultLevel)?defaultLevel:null,
            Budget=budget, Modes=modes, ModeParameter=modeParam,
            Supported=levels.Length>0 || budget!=null ? true : supported
        });
    }
}

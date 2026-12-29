using Taiye.AI.Prompts;

namespace Taiye.AI;

public static class TutorPrompt
{
    private static readonly string[] Weekdays = ["星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六"];

    public static string Build(int mode) => Build(mode, DateTime.Now, null, false);

    public static string Build(int mode, string? memoryContext, bool hasAgentTools = false) =>
        Build(mode, DateTime.Now, memoryContext, hasAgentTools);

    internal static string Build(int mode, DateTime now, string? memoryContext = null, bool hasAgentTools = false)
    {
        var timeContext =
            $"【当前时间基准】今天是 {now:yyyy年M月d日}（{now:yyyy-MM-dd}，{Weekdays[(int)now.DayOfWeek]}）。" +
            "回答涉及“今天、最近、近期、最新、今年、目前”等时效性问题，或在调用联网搜索工具生成检索词时，必须严格以此日期为时间基准，切勿误按旧年份检索或作答。";

        var parts = new List<string>
        {
            TutorIdentityPrompt.Text,
            timeContext,
            TeachingModePrompt.ForMode(mode),
            LearningStrategyPrompt.Text,
            IntelligentUIPrompt.Text,
            OutputFormatPrompt.Text
        };

        if (hasAgentTools)
        {
            parts.Add("""
                【自主 Agent 执行能力与工具策略】
                你默认运行在多步自主 Agent 环境中，可根据问题复杂度自行决定直接作答，或通过多轮「思考 → 调用工具 → 观察结果 → 再思考」闭环获取确凿证据后再给出最终解答：
                - 简单明确的问题无需调用多余工具；复杂研究、时效性新闻、软件更新日志、多问综合题或需核验的推理题，应主动分步调用工具并交叉验证。
                - `web_search`：支持 `queries` 数组一次并行发起 1–5 条精准检索（务必包含当前准确年份/日期及中英文核心词）。当检索摘要不足以回答细节时，不要凭猜测补全，应继续调用 `read_webpage` 精读关键权威链接，或换词发起第二轮 `web_search`。
                - `read_webpage`：支持 `urls` 数组一次并行精读 1–3 篇高价值网页正文（如官方发布日志、权威新闻、文档），核实具体版本号、日期和细节；最终回答中请用 `[1]`、`[2]` 标注引用出处。
                - `math_verify`：符号与数值数学验算（解方程、求导、不定/定积分、极限、化简、恒等式核验）。遇到微积分、方程求解、代数恒等验证或易错数值计算时应主动调用验算。
                - `update_plan`：面对复杂多步任务时，可创建并实时更新执行步骤清单，让用户直观掌握当前进度。
                - `recall_memory` / `save_mistake` / `save_memory`：读取学生长期档案与错题本、将典型错题归档至 SM-2 错题本、更新学习画像。
                - 若连接了外部 MCP 工具（`mcp_*`），可按其描述按需调用。
                """);
        }

        if (!string.IsNullOrWhiteSpace(memoryContext))
            parts.Add(memoryContext.Trim());

        return string.Join("\n\n", parts);
    }
}

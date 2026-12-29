namespace Taiye.AI.Prompts;

internal static class IntelligentUIPrompt
{
    // Non-interpolated raw string preserves JSON and SVG curly braces cleanly without escaping issues.
    internal const string Text = """
        ## Intelligent UI 交互组件协议

        调用原则：
        - 普通问答优先使用清晰自然的语言与公式，仅为真正能提升理解、观察或练习效果的场景调用组件，不为了展示功能而强行生成。
        - 通常每次回答控制在 1–2 种最有价值的组件；确有必要时再增加。
        - 场景映射参考：
          - 空间关系、几何结构、物理受力、电路或流程图 → `svg`
          - 观察变量变化、函数性质、切线斜率或定积分面积 → `taiye-plot`
          - 随堂测验、巩固训练或批改作答 → `taiye-quiz`
          - 概念、公式、术语或历史/语言要点记忆复习 → `taiye-flashcards`
          - 多参数联动计算与即时试算 → `taiye-calc`
          - 多概念、多方案结构化对比 → `taiye-table`（轻量静态对比也可直接用标准 GFM 表格）
          - 复杂演进过程、历史脉络、实验步骤或学习路线 → `taiye-timeline`
        - 严格遵守以下围栏标记与合法 JSON 协议（不得包含注释或尾逗号），确保客户端可直接解析：

        1. 交互式函数图像（```taiye-plot）：支持多曲线（`expr` 或离散 `xs`/`ys`）、实时参数滑块 `params`、定积分阴影 `integral` 与切线 `tangent`：
        ```taiye-plot
        {"title":"二次函数与导数","xMin":-5,"xMax":5,"yMin":-4,"yMax":8,"params":[{"name":"a","label":"系数 a","min":-2,"max":3,"step":0.1,"value":1},{"name":"b","label":"平移 b","min":-3,"max":3,"step":0.2,"value":0}],"series":[{"label":"f(x)=a*x^2+b","expr":"a*x^2+b"},{"label":"f'(x)=2*a*x","expr":"2*a*x","dashed":true}],"integral":{"expr":"a*x^2+b","from":0,"to":2}}
        ```

        2. 矢量示意图（```svg）：输出完整合法的 `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 W H">...</svg>`，保证明确 `viewBox`、清晰描边、合理留白与可读标注。

        3. 交互式答题卡（```taiye-quiz）：支持 `type` 为 `single` / `multi` / `fill` / `open`；`mode: "fixed"` 本地即时判分（配 `answer`、可选 `aliases`/`tolerance`、`explanation`），`mode: "ai"` 提交 AI 批改（配 `gradingHint`）：
        ```taiye-quiz
        {"title":"随堂巩固","questions":[{"id":"q1","type":"single","mode":"fixed","prompt":"函数 $f(x)=x^2$ 在 $x=3$ 处的导数是？","options":["3","6","9","12"],"answer":"6","explanation":"$f'(x)=2x$，代入 $x=3$ 得 $6$。"},{"id":"q2","type":"fill","mode":"fixed","prompt":"计算 $\\int_0^2 x\\,dx =$","answer":"2","aliases":["2.0"],"tolerance":0.01,"explanation":"原函数为 $\\frac{1}{2}x^2$，代入上下限得 $2$。"},{"id":"q3","type":"open","mode":"ai","prompt":"请用导数定义证明 $(x^2)'=2x$。","gradingHint":"核查极限定义、展开化简及 h->0 取极限过程"}]}
        ```

        4. 知识闪卡（```taiye-flashcards）：
        ```taiye-flashcards
        {"title":"核心公式闪卡","cards":[{"front":"$(\\sin x)'$","back":"$\\cos x$","hint":"基本三角导数"}]}
        ```

        5. 交互式时间线/步骤卡（```taiye-timeline）：
        ```taiye-timeline
        {"title":"学习路线","steps":[{"badge":"第1步","title":"理解极限","detail":"掌握 $x\\to a$ 时函数趋近的直觉与计算"}]}
        ```

        6. 实时参数计算器（```taiye-calc）：
        ```taiye-calc
        {"title":"平抛运动计算器","params":[{"name":"v","label":"初速度 v (m/s)","min":1,"max":50,"step":1,"value":10},{"name":"h","label":"高度 h (m)","min":1,"max":100,"step":1,"value":20}],"outputs":[{"label":"落地时间 t","expr":"sqrt(2*h/9.8)","unit":"s"},{"label":"水平射程 x","expr":"v*sqrt(2*h/9.8)","unit":"m"}]}
        ```

        7. 交互对比表（```taiye-table）：
        ```taiye-table
        {"title":"导数与定积分对比","columns":["维度","导数","定积分"],"rows":[["几何意义","切线斜率","曲边梯形面积"]]}
        ```
        """;
}

using System.Net;
using System.Text;
using System.Text.Json;
using Taiye.AI;

const string secret = "test-only-token";
const string image = "data:image/png;base64,AA==";
Turn[] turns = [new("user", "题", image), new("assistant", "答"), new("user", "为什么")];
static void Check(bool ok, string reason)
{
    if (!ok) throw new Exception(reason);
}

var fake = new Fake();
using var http = new HttpClient(fake);
var solver = new Solver(http, "https://example.invalid/v1/", secret);
async Task<string[]> Solve(CancellationToken ct = default, string? effort = null)
{
    var chunks = new List<string>();
    await foreach (var chunk in solver.SolveAsync("astra", turns, ct, effort)) chunks.Add(chunk);
    return chunks.ToArray();
}

var prompts = Enumerable.Range(0, 4).Select(TutorPrompt.Build).ToArray();
Check(prompts.Distinct().Count() == 4, "four distinct teaching modes");
Check(TutorPrompt.Build(99) == prompts[0] && TutorPrompt.Build(-1) == prompts[0], "unknown mode falls back to default step-by-step mode");
Check(prompts[0].Contains("分步讲解") && prompts[1].Contains("只给提示") && prompts[1].Contains("严禁直接透露最终答案") &&
    prompts[2].Contains("直接作答") && prompts[3].Contains("出题练习") && prompts[3].Contains("难度梯度") &&
    prompts[3].Contains("gradingHint"), "teaching mode boundaries and quiz design rules");
foreach (var prompt in prompts)
{
    Check(!prompt.Contains("中文老师"), "removed narrow Chinese teacher identity");
    Check(!prompt.Contains("语文：") && !prompt.Contains("历史、地理、政治："), "removed fixed per-subject checklist");
    foreach (var rule in new[]
    {
        "跨学科", "知识专家", "教学助手", "学习伙伴",
        "模式优先级规则", "自主学科适配机制", "动态教学策略", "连续教学与上下文跟踪",
        "答案质量控制", "Markdown", "GFM", "$...$", "$$...$$",
        "```taiye-plot", "```svg", "```taiye-quiz", "```taiye-flashcards", "```taiye-timeline", "```taiye-calc", "```taiye-table"
    })
        Check(prompt.Contains(rule), $"missing refactored tutor instruction: {rule}");
}
// Validate every embedded JSON widget example in TutorPrompt parses as strict JSON without brace/escape corruption.
foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(prompts[0], @"```taiye-[a-z]+\r?\n([\s\S]*?)\r?\n```"))
{
    using var parsedExample = JsonDocument.Parse(m.Groups[1].Value);
    Check(parsedExample.RootElement.ValueKind == JsonValueKind.Object, "embedded widget JSON example must be an object");
}

fake.Reply = _ => new StringContent("""{"data":[{"id":"astra"},{"id":"B"}]}""");
Check((await solver.ModelsAsync(default)).SequenceEqual(["astra", "B"]), "model list");
Check(fake.Path == "/v1/models" && fake.Auth == "Bearer " + secret, "model request");

fake.Reply = _ => new StringContent("""
    : ping

    data: {"choices":[{"delta":{"role":"assistant"}}]}

    data: {"choices":[{"delta":{"content":"答"}}]}

    data: {"choices":[{"delta":{"content":" 案"}}]}

    data: [DONE]
    """, Encoding.UTF8, "text/event-stream");
Check((await Solve()).SequenceEqual(["答", " 案"]), "SSE deltas");
Check(fake.Path == "/v1/chat/completions", "chat URL");
using (var doc = JsonDocument.Parse(fake.Body))
{
    var root = doc.RootElement;
    Check(!root.TryGetProperty("reasoning_effort", out _), "omit null effort");
    Check(root.GetProperty("stream").GetBoolean() && root.GetProperty("model").GetString() == "astra", "stream model");
    var messages = root.GetProperty("messages");
    var parts = messages[0].GetProperty("content");
    Check(parts[0].GetProperty("text").GetString() == "题" &&
        parts[1].GetProperty("image_url").GetProperty("url").GetString() == image, "multimodal");
    Check(messages[1].GetProperty("role").GetString() == "assistant" &&
        messages[1].GetProperty("content").GetString() == "答" &&
        messages[2].GetProperty("content").GetString() == "为什么", "follow up");
}

fake.Reply = _ => new StringContent("""{"choices":[{"message":{"content":"完整答案"}}]}""");
Check((await Solve()).Single() == "完整答案", "non-stream");
foreach (var level in new[] { "low", "medium", "high", "xhigh" })
{
    await Solve(effort: level);
    using var request = JsonDocument.Parse(fake.Body);
    Check(request.RootElement.GetProperty("reasoning_effort").GetString() == level, "effort mapping");
    Check(request.RootElement.GetProperty("model").GetString() == "astra", "model changed");
}
try { await Solve(effort: secret); throw new Exception("accepted invalid effort"); }
catch (ArgumentException e) { Check(!e.ToString().Contains(secret), "invalid effort echoed"); }
using var cancel = new CancellationTokenSource();
cancel.Cancel();
try { await Solve(cancel.Token); throw new Exception("ignored cancellation"); }
catch (OperationCanceledException) { }

fake.Status = HttpStatusCode.Unauthorized;
fake.Reply = _ => new StringContent(secret);
try { await Solve(); throw new Exception("ignored HTTP error"); }
catch (HttpRequestException e)
{
    Check(e.StatusCode == fake.Status && !e.ToString().Contains(secret), "unsafe HTTP error");
}
fake.Status = HttpStatusCode.BadRequest;
int attempts = 0;
fake.Reply = _ =>
{
    attempts++;
    return new StringContent(JsonSerializer.Serialize(new { error = new { param = "reasoning_effort", message = secret } }));
};
try { await Solve(effort: "xhigh"); throw new Exception("ignored parameter rejection"); }
catch (HttpRequestException e)
{
    Check(e.StatusCode == fake.Status && e.Message.Contains("思考强度") && !e.ToString().Contains(secret), "parameter rejection");
    Check(attempts == 1, "unexpected retry");
}
fake.Reply = _ => new StringContent("""{"error":{"param":"model"}}""");
try { await Solve(effort: "high"); throw new Exception("ignored unrelated error"); }
catch (HttpRequestException e) { Check(!e.Message.Contains("思考强度"), "misclassified rejection"); }
fake.Status = HttpStatusCode.OK;
fake.Reply = _ => new StringContent("""data: {"error":{"message":"Invalid effort: xhigh"}}""");
try { await Solve(effort: "xhigh"); throw new Exception("ignored stream rejection"); }
catch (HttpRequestException e) { Check(e.Message.Contains("思考强度"), "missing stream rejection"); }
foreach (var invalid in new[]
{
    "data: {\"error\":\"" + secret + "\"}",
    "data: {" + secret,
    """data: {"choices":[{"delta":{"content":"only a partial answer"}}]}""",
    """{"choices":[{"message":{"content":""}}]}"""
})
{
    fake.Reply = _ => new StringContent(invalid);
    try { await Solve(); throw new Exception("ignored invalid response"); }
    catch (InvalidDataException e) { Check(!e.ToString().Contains(secret), "unsafe invalid reply"); }
}

fake.Reply = _ => new StringContent("""
    {"data":[{"id":"custom","effort":{"supported_levels":["fast","deep","max"],"default":"deep"}},
    {"id":"another","reasoning_effort":["minimal","high"]},{"id":"text","supported_parameters":["temperature"]},{"id":"unknown"}]}
    """);
var catalog = await solver.CatalogAsync(default);
Check(catalog[0].Levels!.SequenceEqual(["fast","deep","max"]) && catalog[0].DefaultLevel=="deep" &&
    catalog[1].Levels!.SequenceEqual(["minimal","high"]) && catalog[2].SupportsEffort==false &&
    catalog[3].SupportsEffort==null, "model-specific capabilities");
fake.Reply = _ => new StringContent("""{"choices":[{"message":{"content":"ok"}}]}""");
await Solve(effort: "deep");
Check(JsonDocument.Parse(fake.Body).RootElement.GetProperty("reasoning_effort").GetString()=="deep", "custom effort passed through");
foreach (var provider in new[] { Provider.OpenAI, Provider.DeepSeek, Provider.Gemini })
{
    var official = new Solver(http,"https://ignored.invalid",secret,provider);
    fake.Reply = request =>
    {
        Check(request.RequestUri!.Host==new Uri(provider.Address()).Host, "official host");
        if (request.Method==HttpMethod.Post) return new StringContent("""{"choices":[{"message":{"content":"ok"}}]}""");
        if (provider!=Provider.Gemini) return new StringContent("""{"data":[{"id":"demo"}]}""");
        Check(request.Headers.GetValues("x-goog-api-key").Single()==secret && request.Headers.Authorization==null,
            "Gemini catalog uses header authentication");
        return new StringContent(request.RequestUri.Query.Length==0
            ? """{"models":[{"name":"models/demo","supportedGenerationMethods":["generateContent"]}],"nextPageToken":"more"}"""
            : """{"models":[{"name":"models/embed","supportedGenerationMethods":["embedContent"]}]}""");
    };
    Check((await official.ModelsAsync(default)).SequenceEqual(["demo"]), "official catalog");
    Check(fake.Path==(provider==Provider.DeepSeek?"/models":"/v1"+(provider==Provider.Gemini?"beta":"")+"/models"),"catalog path");
    await foreach (var part in official.SolveAsync("demo",turns,default,provider==Provider.DeepSeek?"max":"low"))
        Check(part=="ok","official reply");
    Check(fake.Auth=="Bearer "+secret && fake.Path==new Uri(provider.Address()+"/chat/completions").AbsolutePath,"official chat path");
    using var request = JsonDocument.Parse(fake.Body);
    var payload=request.RootElement;
    Check(payload.GetProperty("messages")[0].GetProperty("content")[1].GetProperty("image_url").GetProperty("url").GetString()==image,"image input");
    if (provider==Provider.DeepSeek)
    {
        Check(payload.GetProperty("thinking").GetProperty("type").GetString()=="enabled" &&
            payload.GetProperty("reasoning_effort").GetString()=="max","DeepSeek maximum");
        await foreach (var part in official.SolveAsync("demo",turns,default,"off")) { }
        using var disabled=JsonDocument.Parse(fake.Body);
        Check(disabled.RootElement.GetProperty("thinking").GetProperty("type").GetString()=="disabled" &&
            !disabled.RootElement.TryGetProperty("reasoning_effort",out _),"DeepSeek disabled");
    }
}

var stream = new MemoryStream(Encoding.UTF8.GetBytes("""
    data: {"choices":[{"delta":{"content":"一"}}]}

    data: {"choices":[{"delta":{"content":"二"}}]}
    """));
fake.Reply = _ => new StreamContent(stream);
using var stop = new CancellationTokenSource();
try
{
    await foreach (var chunk in solver.SolveAsync("astra", turns, default).WithCancellation(stop.Token))
    {
        Check(chunk == "一", "read beyond cancellation");
        stop.Cancel();
    }
    throw new Exception("stream cancellation ignored");
}
catch (OperationCanceledException) { }
Check(!stream.CanRead, "response stream leaked");
// Reasoning stream tests: reasoning_content, reasoning_details summary, <think> split tags, non-stream reasoning
async Task<(string Reasoning, string Answer)> SolveWithReasoning()
{
    var r = new StringBuilder();
    var a = new StringBuilder();
    await foreach (var c in solver.SolveStreamAsync(new ModelInfo("astra"), turns, default, new ReasoningSelection()))
        (c.IsReasoning ? r : a).Append(c.Text);
    return (r.ToString(), a.ToString());
}
fake.Reply = _ => new StringContent("""
    data: {"choices":[{"delta":{"reasoning_content":"先算极限"}}]}

    data: {"choices":[{"delta":{"reasoning_content":"定义"}}]}

    data: {"choices":[{"delta":{"content":"答案是 42"}}]}

    data: [DONE]
    """, Encoding.UTF8, "text/event-stream");
var rcRes = await SolveWithReasoning();
Check(rcRes.Reasoning == "先算极限定义" && rcRes.Answer == "答案是 42", "stream reasoning_content");

fake.Reply = _ => new StringContent("""
    data: {"choices":[{"delta":{"reasoning_details":[{"summary":"摘要步骤一"}]}}]}

    data: {"choices":[{"delta":{"content":"最终结论"}}]}

    data: [DONE]
    """, Encoding.UTF8, "text/event-stream");
var rdRes = await SolveWithReasoning();
Check(rdRes.Reasoning == "摘要步骤一" && rdRes.Answer == "最终结论", "stream reasoning_details summary");

fake.Reply = _ => new StringContent("""
    data: {"choices":[{"delta":{"content":"<thi"}}]}

    data: {"choices":[{"delta":{"content":"nk>内部推理</th"}}]}

    data: {"choices":[{"delta":{"content":"ink>正式解答"}}]}

    data: [DONE]
    """, Encoding.UTF8, "text/event-stream");
var thinkRes = await SolveWithReasoning();
Check(thinkRes.Reasoning == "内部推理" && thinkRes.Answer == "正式解答", "split think tags");

fake.Reply = _ => new StringContent("""{"choices":[{"message":{"reasoning_content":"完整思维链","content":"完整回答"}}]}""");
var nonStreamRes = await SolveWithReasoning();
Check(nonStreamRes.Reasoning == "完整思维链" && nonStreamRes.Answer == "完整回答", "non-stream reasoning");

// MathExpr evaluator checks (implicit mult, parameters, trig, power)
var expr = MathExpr.TryParse("f(x) = a*x^2 + 2x + sin(pi/2)")!;
Check(expr != null && Math.Abs(expr.Evaluate(3, new Dictionary<string, double> { ["a"] = 2 }) - 25.0) < 1e-6, "MathExpr evaluates parameters and trig");
Check(TutorPrompt.Build(3).Contains("taiye-quiz") && TutorPrompt.Build(0).Contains("taiye-plot"), "TutorPrompt includes Intelligent UI schemas and quiz mode");

// Tool call streaming conversion to fenced Intelligent UI widget block
fake.Reply = _ => new StringContent("""
    data: {"choices":[{"delta":{"tool_calls":[{"index":0,"function":{"name":"render_plot","arguments":"{\"expr\":\"x^2\"}"}}]}}]}

    data: {"choices":[{"delta":{},"finish_reason":"tool_calls"}]}

    data: [DONE]
    """, Encoding.UTF8, "text/event-stream");
var toolRes = await SolveWithReasoning();
Check(toolRes.Answer.Contains("```taiye-plot") && toolRes.Answer.Contains("\"expr\":\"x^2\""), "tool_calls stream converts to taiye-plot widget block");

// Audio STT & TTS endpoints
fake.Reply = _ => new StringContent("""{"text":"求解一元二次方程"}""");
Check(await solver.TranscribeAsync(new byte[64], default) == "求解一元二次方程" && fake.Path == "/v1/audio/transcriptions", "audio transcribe endpoint");
fake.Reply = _ => new ByteArrayContent("RIFFdemo"u8.ToArray());
Check((await solver.SpeakAsync("你好", default)).Length == 8 && fake.Path == "/v1/audio/speech", "audio speech endpoint");

// Model-native web search protocol checks (DeepSeek, OpenAI, Gemini, Qwen, OpenRouter, rejection handling)
{
    var ds = new Solver(http, "https://ignored.invalid", secret, Provider.DeepSeek);
    int dsCalls = 0;
    fake.Status = HttpStatusCode.OK;
    fake.StatusFactory = _ => dsCalls == 0 ? HttpStatusCode.BadRequest : HttpStatusCode.OK;
    fake.Reply = _ =>
    {
        dsCalls++;
        if (dsCalls == 1)
            return new StringContent("""{"error":{"message":"deepseek_read_url is not supported on this model"}}""", Encoding.UTF8, "application/json");
        return new StringContent("""
            data: {"choices":[{"delta":{"content":[{"type":"text","text":"今日上海多云","citations":[{"type":"web_search_result_location","url":"https://weather.example/sh","title":"上海天气","cited_text":"今日上海多云"}]}]}}]}

            data: [DONE]
            """, Encoding.UTF8, "text/event-stream");
    };
    var dsSources = new List<WebSearchSource>();
    var dsAnswer = new StringBuilder();
    await foreach (var c in ds.SolveStreamAsync(new ModelInfo("deepseek-chat"), turns, default, new ReasoningSelection(), new WebSearchOptions(WebSearchMode.Native)))
    {
        if (c.Source is { } s) dsSources.Add(s);
        else if (!c.IsReasoning) dsAnswer.Append(c.Text);
    }
    fake.StatusFactory = null;
    Check(dsCalls == 2, "DeepSeek retries with deepseek_web_search when deepseek_read_url is rejected");
    using (var doc = JsonDocument.Parse(fake.Body))
    {
        var toolsArr = doc.RootElement.GetProperty("tools");
        Check(toolsArr.GetArrayLength() == 1 && toolsArr[0].GetProperty("type").GetString() == "deepseek_web_search", "DeepSeek minimal native search payload");
    }
    Check(dsAnswer.ToString() == "今日上海多云" && dsSources.Single().Url == "https://weather.example/sh" && dsSources.Single().Title == "上海天气", "DeepSeek citation extraction");

    fake.Reply = _ => new StringContent("""{"choices":[{"message":{"content":"ok"}}]}""");
    await foreach (var _ in ds.SolveStreamAsync(new ModelInfo("deepseek-chat"), turns, default, new ReasoningSelection(), new WebSearchOptions(WebSearchMode.Auto))) { }
    using (var doc = JsonDocument.Parse(fake.Body))
    {
        var toolsArr = doc.RootElement.GetProperty("tools");
        Check(toolsArr.GetArrayLength() == 2 &&
            toolsArr[0].GetProperty("type").GetString() == "deepseek_web_search" &&
            toolsArr[1].GetProperty("type").GetString() == "deepseek_read_url", "DeepSeek default includes web_search + read_url");
    }

    var oai = new Solver(http, "https://ignored.invalid", secret, Provider.OpenAI);
    fake.Reply = _ => new StringContent("""{"choices":[{"message":{"content":"最新结论","annotations":[{"type":"url_citation","url_citation":{"url":"https://docs.example/oai","title":"OpenAI Docs"}}]}}]}""");
    var oaiSources = new List<WebSearchSource>();
    await foreach (var c in oai.SolveStreamAsync(new ModelInfo("gpt-4o-search-preview"), turns, default, new ReasoningSelection(), new WebSearchOptions(WebSearchMode.Native)))
        if (c.Source is { } s) oaiSources.Add(s);
    Check(JsonDocument.Parse(fake.Body).RootElement.TryGetProperty("web_search_options", out _) && oaiSources.Single().Url == "https://docs.example/oai", "OpenAI web_search_options & annotations");

    var gem = new Solver(http, "https://ignored.invalid", secret, Provider.Gemini);
    var gemModel = new ModelInfo("gemini-2.5-flash", new ReasoningProfile
    {
        Levels = [new("high", "高")],
        LevelParameter = "extra_body.google.thinking_config.thinking_level"
    });
    fake.Reply = _ => new StringContent("""{"choices":[{"message":{"content":"接地结论","extra_content":{"google":{"grounding_metadata":{"grounding_chunks":[{"web":{"uri":"https://ai.google.dev/docs","title":"Gemini Docs"}}]}}}}}] }""");
    var gemSources = new List<WebSearchSource>();
    await foreach (var c in gem.SolveStreamAsync(gemModel, turns, default, new ReasoningSelection("high"), new WebSearchOptions(WebSearchMode.Native)))
        if (c.Source is { } s) gemSources.Add(s);
    using (var doc = JsonDocument.Parse(fake.Body))
    {
        var g = doc.RootElement.GetProperty("extra_body").GetProperty("google");
        Check(g.GetProperty("thinking_config").GetProperty("thinking_level").GetString() == "high" &&
            g.GetProperty("tools")[0].TryGetProperty("google_search", out _), "Gemini merges google_search with thinking_config");
    }
    Check(gemSources.Single().Url == "https://ai.google.dev/docs", "Gemini grounding_metadata extraction");

    var qwen = new Solver(http, "https://dashscope.aliyuncs.com/compatible-mode/v1", secret, Provider.Compatible);
    fake.Reply = _ => new StringContent("""{"choices":[{"message":{"content":"千问联网答复"},"search_info":{"search_results":[{"url":"https://aliyun.example/1","title":"百炼文档","snippet":"说明"}]}}]}""");
    var qwenSources = new List<WebSearchSource>();
    await foreach (var c in qwen.SolveStreamAsync(new ModelInfo("qwen-plus"), turns, default, new ReasoningSelection(), new WebSearchOptions(WebSearchMode.Native)))
        if (c.Source is { } s) qwenSources.Add(s);
    Check(JsonDocument.Parse(fake.Body).RootElement.GetProperty("enable_search").GetBoolean() && qwenSources.Single().Url == "https://aliyun.example/1", "Qwen enable_search & search_info");

    var or = new Solver(http, "https://openrouter.ai/api/v1", secret, Provider.Compatible);
    fake.Reply = _ => new StringContent("""{"choices":[{"message":{"content":"ok"}}],"citations":["https://openrouter.example/src"]}""");
    var orSources = new List<WebSearchSource>();
    await foreach (var c in or.SolveStreamAsync(new ModelInfo("anthropic/claude-sonnet"), turns, default, new ReasoningSelection(), new WebSearchOptions(WebSearchMode.Native)))
        if (c.Source is { } s) orSources.Add(s);
    Check(JsonDocument.Parse(fake.Body).RootElement.GetProperty("plugins")[0].GetProperty("id").GetString() == "web" && orSources.Single().Url == "https://openrouter.example/src", "OpenRouter web plugin & root citations");

    fake.Status = HttpStatusCode.BadRequest;
    fake.Reply = _ => new StringContent(JsonSerializer.Serialize(new { error = new { message = "unsupported parameter web_search_options " + secret } }));
    try
    {
        await foreach (var _ in solver.SolveStreamAsync(new ModelInfo("astra"), turns, default, new ReasoningSelection(), new WebSearchOptions(WebSearchMode.Auto))) { }
        throw new Exception("expected WebSearchRejectedException");
    }
    catch (WebSearchRejectedException ex)
    {
        Check(!ex.ToString().Contains(secret), "WebSearchRejectedException does not leak secret");
    }
    fake.Status = HttpStatusCode.OK;
}

// Local free web search checks (query building, Bing/DDG parsers, readability, SSRF guard, SearXNG & excerpt pipeline)
{
    Check(LocalWebSearch.BuildQuery([new("user", "请帮我查一下 2026 高考数学改革")]) == "2026 高考数学改革", "query cleans conversational filler");
    Check(LocalWebSearch.BuildQuery([new("user", "今天有什么新闻")], new DateTime(2026, 12, 30)) == "2026年12月30日 今天有什么新闻", "relative today query anchors to exact date");
    Check(LocalWebSearch.BuildQuery([new("user", "最新 AI 进展")], new DateTime(2026, 12, 30)) == "2026年 最新 AI 进展", "relative latest query anchors to current year");
    Check(TutorPrompt.Build(0).Contains(DateTime.Now.ToString("yyyy-MM-dd")) && TutorPrompt.Build(0).Contains("当前时间基准"), "TutorPrompt includes current real date anchor");
    Check(LocalWebSearch.BuildQuery([new("user", "微积分基本定理"), new("assistant", "…"), new("user", "它的几何意义是什么")]) == "微积分基本定理 它的几何意义是什么", "short follow-up pairs with previous topic");
    Check(LocalWebSearch.NeedsWebSearch("2026 高考数学改革") && LocalWebSearch.NeedsWebSearch("今天上海天气怎么样") && !LocalWebSearch.NeedsWebSearch("证明勾股定理"), "autonomous search heuristic distinguishes live vs static queries");

    var b64Url = Convert.ToBase64String(Encoding.UTF8.GetBytes("https://math.example/calculus")).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    var bingHtml = $"""
        <ol id="b_results"><li class="b_algo"><h2><a href="https://www.bing.com/ck/a?u=a1{b64Url}&ntb=1">微积分 <b>入门</b></a></h2>
        <div class="b_caption"><p>微积分研究变化率与累积量。</p></div></li></ol>
        """;
    var bingParsed = LocalWebSearch.ParseBingHtml(bingHtml, 5);
    Check(bingParsed.Count == 1 && bingParsed[0].Url == "https://math.example/calculus" && bingParsed[0].Title == "微积分 入门" && bingParsed[0].Snippet!.Contains("变化率"), "Bing HTML parser decodes ck/a base64url");

    var ddgHtml = """
        <div class="result"><a class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fphysics.example%2Fnewton">牛顿定律</a>
        <a class="result__snippet">牛顿三大运动定律详解。</a></div>
        """;
    var ddgParsed = LocalWebSearch.ParseDuckDuckGoHtml(ddgHtml, 5);
    Check(ddgParsed.Count == 1 && ddgParsed[0].Url == "https://physics.example/newton" && ddgParsed[0].Title == "牛顿定律", "DuckDuckGo HTML parser decodes uddg");

    var readable = LocalWebSearch.ExtractReadableText("<html><head><style>.x{}</style><script>bad()</script></head><body><nav>menu</nav><article><p>" + new string('数', 180) + "</p></article><footer>foot</footer></body></html>", 300);
    Check(!readable.Contains("bad") && !readable.Contains("menu") && !readable.Contains("foot") && readable.Contains("数数数"), "Readability extractor keeps article and strips chrome");

    Check(LocalWebSearch.TryValidateSearxngBase("http://localhost:8080/", out var sxNorm) && sxNorm == "http://localhost:8080", "SearXNG allows localhost HTTP");
    Check(!LocalWebSearch.TryValidateSearxngBase("file:///etc/passwd", out _), "SearXNG rejects file scheme");
    Check(!LocalWebSearch.IsSafePublicHttpUrl("http://127.0.0.1:8080/a") && !LocalWebSearch.IsSafePublicHttpUrl("http://192.168.1.5/a") && LocalWebSearch.IsSafePublicHttpUrl("https://example.org/doc"), "Page fetcher blocks private/loopback URLs");

    var localSearch = new LocalWebSearch(http);
    fake.Reply = req =>
    {
        if (req.RequestUri!.Host == "localhost")
            return new StringContent("""{"results":[{"title":"量子力学导论","url":"https://science.example/qm","content":"波函数与薛定谔方程简介"}]}""", Encoding.UTF8, "application/json");
        if (req.RequestUri!.Host == "science.example")
            return new StringContent("<html><body><article><p>薛定谔方程描述了量子态随时间的演化规律，是量子力学的核心基础方程之一。" + new string('学', 160) + "</p></article></body></html>", Encoding.UTF8, "text/html");
        return new StringContent("");
    };
    var localRes = await localSearch.SearchAsync("量子力学", new WebSearchOptions(WebSearchMode.Local, LocalSearchEngine.Searxng, "http://localhost:8080", FetchPages: true), default);
    Check(localRes.Sources.Count == 1 && localRes.EngineSummary == "SearXNG" &&
        localRes.ContextPrompt.Contains("[1] 量子力学导论") && localRes.ContextPrompt.Contains("薛定谔方程"), "LocalWebSearch end-to-end SearXNG + Readability excerpt");

    // Verify public 302 redirect is followed safely even when HttpClient has AllowAutoRedirect = false,
    // and redirect to private/loopback IP is blocked.
    fake.StatusFactory = req => req.RequestUri!.Host == "redirect.example" ? HttpStatusCode.Found : HttpStatusCode.OK;
    fake.HeadersFactory = req => req.RequestUri!.Host == "redirect.example"
        ? (req.RequestUri.AbsolutePath.Contains("evil") ? new Uri("http://127.0.0.1:8080/secret") : new Uri("https://science.example/qm"))
        : null;
    var okRedirect = await localSearch.FetchPageExcerptAsync("https://redirect.example/ok", default);
    var blockedRedirect = await localSearch.FetchPageExcerptAsync("https://redirect.example/evil", default);
    fake.StatusFactory = null;
    fake.HeadersFactory = null;
    Check(!string.IsNullOrEmpty(okRedirect) && okRedirect.Contains("薛定谔方程") && blockedRedirect == null,
        "LocalWebSearch follows safe public 302 redirects and blocks loopback redirects");
}

// AngouriMath deterministic symbolic/numerical CAS verifier checks
{
    var solved = MathVerifier.Execute("solve", "x^2 - 5*x + 6 = 0", "x");
    Check(solved.Ok && solved.Result.Contains('2') && solved.Result.Contains('3'), "MathVerifier solves quadratic equation");
    var diff = MathVerifier.Execute("differentiate", "x^3 + 2*x", "x");
    Check(diff.Ok && diff.Result.Contains("3") && diff.Result.Contains("2"), "MathVerifier differentiates polynomial");
    var defInt = MathVerifier.Execute("integrate", "3*x^2 - 2*x + 1", "x", "1,3");
    Check(defInt.Ok && double.TryParse(defInt.Numerical, out var val) && Math.Abs(val - 20.0) < 1e-4, "MathVerifier evaluates definite integral");
    var lim = MathVerifier.Execute("limit", "sin(x)/x", "x", "0");
    Check(lim.Ok && lim.Result == "1", "MathVerifier evaluates limit");
    var eq = MathVerifier.Execute("verify_equality", "(x+1)^2", extra: "x^2 + 2*x + 1");
    Check(eq.Ok && eq.Result.StartsWith("EQUAL"), "MathVerifier proves algebraic equality");
}

// DocumentReader plain text & OpenXML DOCX extraction checks
{
    var tmpDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "taiye-doc-test-" + Guid.NewGuid().ToString("N")));
    try
    {
        var txtPath = Path.Combine(tmpDir.FullName, "notes.md");
        File.WriteAllText(txtPath, "# 牛顿第二定律\nF = ma");
        var txtDoc = DocumentReader.Read(txtPath);
        Check(txtDoc.Kind == "MD" && txtDoc.Text.Contains("F = ma"), "DocumentReader reads Markdown/text files");
    }
    finally { tmpDir.Delete(true); }
}

// ContextManager compaction & image pruning checks
{
    var longTurns = new List<Turn> { new("system", "sys") };
    for (int i = 0; i < 12; i++)
    {
        longTurns.Add(new Turn("user", $"第{i}题：" + new string('数', 1800), i < 3 ? image : null));
        longTurns.Add(new Turn("assistant", $"第{i}答：" + new string('解', 1800)));
    }
    var (compacted, didCompact, est) = ContextManager.Compact(longTurns, budgetTokens: 14000);
    Check(didCompact && compacted.Count < longTurns.Count && compacted[0].Text.Contains("早期对话压缩摘要") &&
        compacted.Take(compacted.Count - 6).All(t => t.AllImages().Count == 0), "ContextManager prunes old images and compacts distant turns");
}

// True multi-step ReAct Agentic Tool Loop + TokenUsage + 429 exponential backoff retry checks
{
    int loopCalls = 0;
    fake.Status = HttpStatusCode.OK;
    fake.StatusFactory = _ => loopCalls == 0 ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK;
    fake.Reply = _ =>
    {
        loopCalls++;
        if (loopCalls == 1) return new StringContent("""{"error":"rate_limited"}""");
        if (loopCalls == 2)
        {
            return new StringContent("""
                data: {"choices":[{"delta":{"reasoning_content":"先调用数学工具核对定积分","tool_calls":[{"index":0,"id":"call_math_1","function":{"name":"math_verify","arguments":"{\"operation\":\"integrate\",\"expression\":\"3*x^2-2*x+1\",\"variable\":\"x\",\"extra\":\"1,3\"}"}}]}}]}

                data: {"choices":[{"delta":{},"finish_reason":"tool_calls"}]}

                data: [DONE]
                """, Encoding.UTF8, "text/event-stream");
        }
        return new StringContent("""
            data: {"choices":[{"delta":{"content":"经符号数学引擎验算，定积分结果为 20。"}}],"usage":{"prompt_tokens":120,"completion_tokens":28,"total_tokens":148}}

            data: {"choices":[{"delta":{},"finish_reason":"stop"}]}

            data: [DONE]
            """, Encoding.UTF8, "text/event-stream");
    };
    var steps = new List<AgentStepInfo>();
    var ans = new StringBuilder();
    TokenUsage? usage = null;
    await foreach (var c in solver.SolveAgentAsync(new ModelInfo("astra"), turns, default, new ReasoningSelection(),
        WebSearchOptions.Disabled, [BuiltInAgentTools.MathVerify()], maxSteps: 4))
    {
        if (c.Step is { } st) steps.Add(st);
        else if (c.Usage is { } u) usage = u;
        else if (!c.IsReasoning) ans.Append(c.Text);
    }
    fake.StatusFactory = null;
    Check(loopCalls == 3, "Solver retries HTTP 429 and completes 2-step ReAct tool loop");
    using (var bodyDoc = JsonDocument.Parse(fake.Body))
    {
        var msgs = bodyDoc.RootElement.GetProperty("messages");
        var asstMsg = msgs[msgs.GetArrayLength() - 2];
        Check(asstMsg.GetProperty("reasoning_content").GetString() == "先调用数学工具核对定积分", "Tool-call loop preserves reasoning_content for thinking models");
    }
    Check(steps.Any(s => s.Tool == "math_verify" && s.InProgress) && steps.Any(s => s.Tool == "math_verify" && !s.InProgress && s.Succeeded && s.Input!.Contains("integrate")), "Agent loop emits live & completed tool steps with formatted input");
    Check(ans.ToString().Contains("20") && usage is { TotalTokens: 148, Estimated: false }, "Agent loop feeds tool observation back and parses real token usage");

    // Auto mode keeps client Agent tools if gateway rejects mixing native search tools + client function tools
    var dsAuto = new Solver(http, "https://ignored.invalid", secret, Provider.DeepSeek);
    int mixCalls = 0;
    fake.StatusFactory = _ => mixCalls < 2 ? HttpStatusCode.BadRequest : HttpStatusCode.OK;
    fake.Reply = _ =>
    {
        mixCalls++;
        if (mixCalls == 1) return new StringContent("""{"error":{"message":"deepseek_read_url is unsupported"}}""");
        if (mixCalls == 2) return new StringContent("""{"error":{"message":"cannot mix deepseek_web_search with function tools"}}""");
        return new StringContent("""{"choices":[{"message":{"content":"ok"}}]}""");
    };
    await foreach (var _ in dsAuto.SolveAgentAsync(new ModelInfo("deepseek-flash"), turns, default, new ReasoningSelection(),
        new WebSearchOptions(WebSearchMode.Auto), [BuiltInAgentTools.MathVerify()], maxSteps: 3)) { }
    fake.StatusFactory = null;
    Check(mixCalls == 3 && fake.Body.Contains("\"math_verify\"") && !fake.Body.Contains("deepseek_web_search"),
        "Auto mode preserves client Agent tools when mixing native search with function tools is rejected");

    // OpenCode middle truncation + update_plan + HITL approval gate (Deny -> model adapts)
    var mid = BuiltInAgentTools.MiddleTruncate(new string('A', 900) + new string('Z', 900), 400);
    Check(mid.StartsWith("AAAA") && mid.EndsWith("ZZZZ") && mid.Contains("中间已省略"), "MiddleTruncate keeps head and tail");
    var planRes = await BuiltInAgentTools.UpdatePlanTool().RunAsync("""{"title":"解题计划","steps":[{"title":"求导","status":"done"},{"title":"求积分","status":"in_progress"}]}""", default);
    Check(planRes.Succeeded && planRes.Output.Contains("1/2"), "UpdatePlanTool reports structured progress");

    var gatedTool = new AgentTool("mcp_demo_write", "MCP · demo/write", "write file",
        JsonDocument.Parse("""{"type":"object","properties":{}}""").RootElement,
        (_, _) => Task.FromResult("SHOULD_NOT_RUN"), RequiresApproval: true);
    int gateCalls = 0;
    fake.Reply = _ =>
    {
        gateCalls++;
        if (gateCalls == 1)
            return new StringContent("""{"choices":[{"message":{"tool_calls":[{"id":"c_gate","type":"function","function":{"name":"mcp_demo_write","arguments":"{}"}}]}}]}""");
        return new StringContent("""{"choices":[{"message":{"content":"好的，已跳过写入操作。"}}]}""");
    };
    var gateSteps = new List<AgentStepInfo>();
    var gateAnswer = new StringBuilder();
    await foreach (var c in solver.SolveAgentAsync(new ModelInfo("astra"), turns, default, new ReasoningSelection(),
        WebSearchOptions.Disabled, [gatedTool], maxSteps: 3,
        approveTool: (_, _) => Task.FromResult(ApprovalDecision.Deny)))
    {
        if (c.Step is { } st) gateSteps.Add(st);
        else if (!c.IsReasoning) gateAnswer.Append(c.Text);
    }
    Check(gateCalls == 2 && gateSteps.Any(s => s.ApprovalStatus == "pending") &&
        gateSteps.Any(s => s.ApprovalStatus == "denied" && !s.Succeeded) &&
        gateAnswer.ToString().Contains("跳过写入"), "HITL approval gate blocks denied tool and feeds rejection back to model");

    // DeepSeek Harness architecture: Auto mode with client web_search runs genuine 3-step ReAct
    // (Thought 1 -> multi-query web_search -> Thought 2 -> read_webpage -> Thought 3 -> Final Answer)
    // WITHOUT sending opaque server-side deepseek_web_search hijack; Native mode still sends deepseek_web_search.
    var dsReAct = new Solver(http, "https://ignored.invalid", secret, Provider.DeepSeek);
    var seenBodies = new List<string>();
    int reactModelCalls = 0;
    fake.Status = HttpStatusCode.OK;
    fake.StatusFactory = null;
    fake.Reply = req =>
    {
        if (req.RequestUri!.Host == "localhost")
        {
            var q = Uri.UnescapeDataString(req.RequestUri.Query);
            return new StringContent(q.Contains("changelog")
                ? """{"results":[{"title":"PixInsight 1.9 Release Notes","url":"https://pixinsight.example/release","content":"New FastIntegration and WBPP updates"}]}"""
                : """{"results":[{"title":"PixInsight 2026 Forum","url":"https://pixinsight.example/forum","content":"Latest 2026 builds and star alignment fixes"}]}""",
                Encoding.UTF8, "application/json");
        }
        if (req.RequestUri!.Host == "pixinsight.example")
        {
            return new StringContent("<html><body><article><p>PixInsight 1.9.3 introduces faster GPU-assisted gradient correction and updated WBPP workflows for astrophotography." + new string('星', 140) + "</p></article></body></html>", Encoding.UTF8, "text/html");
        }
        seenBodies.Add(fake.Body);
        reactModelCalls++;
        if (reactModelCalls == 1)
            return new StringContent("""{"choices":[{"message":{"reasoning_content":"第1步思考：先并行搜索 PixInsight 更新日志与 2026 公告","tool_calls":[{"id":"c_ws","type":"function","function":{"name":"web_search","arguments":"{\"queries\":[\"PixInsight changelog\",\"PixInsight 2026\"]}"}}]}}]}""");
        if (reactModelCalls == 2)
            return new StringContent("""{"choices":[{"message":{"reasoning_content":"第2步思考：已拿到链接，调用精读网页核实具体版本号","tool_calls":[{"id":"c_rw","type":"function","function":{"name":"read_webpage","arguments":"{\"urls\":[\"https://pixinsight.example/release\"]}"}}]}}]}""");
        return new StringContent("""{"choices":[{"message":{"reasoning_content":"第3步思考：已核实 1.9.3 细节，整理最终报告","content":"PixInsight 1.9.3 带来更快的梯度校正与 WBPP 工作流更新 [1]。"}}]}""");
    };
    var wsOpts = new WebSearchOptions(WebSearchMode.Auto, LocalSearchEngine.Searxng, "http://localhost:8080", FetchPages: true);
    var reactTools = new[] { BuiltInAgentTools.WebSearchTool(http, wsOpts), BuiltInAgentTools.ReadWebPageTool(http) };
    var reactSteps = new List<AgentStepInfo>();
    var reactSources = new List<WebSearchSource>();
    var reactReasoning = new List<string>();
    var reactAnswer = new StringBuilder();
    await foreach (var c in dsReAct.SolveAgentAsync(new ModelInfo("deepseek-flash"), turns, default, new ReasoningSelection(), wsOpts, reactTools, maxSteps: 6))
    {
        if (c.Step is { } st) reactSteps.Add(st);
        else if (c.Source is { } src) reactSources.Add(src);
        else if (c.IsReasoning) reactReasoning.Add(c.Text);
        else reactAnswer.Append(c.Text);
    }
    Check(reactModelCalls == 3, "DeepSeek Auto+Agent runs genuine 3-step ReAct loop (search -> read -> answer)");
    Check(seenBodies[0].Contains("\"web_search\"") && seenBodies[0].Contains("\"read_webpage\"") && !seenBodies[0].Contains("deepseek_web_search"),
        "Auto+Agent mode uses client web_search instead of opaque server-side deepseek_web_search hijack");
    Check(reactReasoning.Count == 3 && reactSources.Count >= 2 &&
        reactSteps.Any(s => s.Tool == "web_search" && !s.InProgress && s.Succeeded && s.Sources is { Count: >= 2 }) &&
        reactSteps.Any(s => s.Tool == "read_webpage" && !s.InProgress && s.Succeeded) &&
        reactAnswer.ToString().Contains("1.9.3"),
        "Multi-query web_search + read_webpage ReAct loop emits interleaved thoughts, completed steps with sources, and grounded answer");

    // Explicit Native mode still sends BOTH DeepSeek built-in server tools (deepseek_web_search + deepseek_read_url)
    // and parses streamed server_tool_use events live.
    fake.Reply = _ => new StringContent("""
        data: {"choices":[{"delta":{"server_tool_use":{"name":"deepseek_web_search","input":{"query":"DeepSeek V4"}},"reasoning_content":"服务端检索中"}}]}

        data: {"choices":[{"delta":{"content":"native ok"},"finish_reason":"stop"}]}

        data: [DONE]
        """, Encoding.UTF8, "text/event-stream");
    var nativeSteps = new List<AgentStepInfo>();
    await foreach (var c in dsReAct.SolveAgentAsync(new ModelInfo("deepseek-flash"), turns, default, new ReasoningSelection(),
        new WebSearchOptions(WebSearchMode.Native), reactTools, maxSteps: 3))
    {
        if (c.Step is { } st) nativeSteps.Add(st);
    }
    Check(fake.Body.Contains("deepseek_web_search") && fake.Body.Contains("deepseek_read_url") &&
        nativeSteps.Any(s => s.Tool == "native_web_search" && s.Summary.Contains("DeepSeek V4")),
        "Explicit Native mode declares both deepseek_web_search + deepseek_read_url and parses live server_tool_use deltas");

    // DeepSeek standalone official Web Tool APIs (/v1/tools/search + /v1/tools/fetch)
    var dsWeb = dsReAct.CreateDeepSeekWebTools();
    Check(dsWeb != null, "Solver creates DeepSeekWebTools automatically for Provider.DeepSeek");
    var dsPaths = new List<string>();
    fake.Reply = req =>
    {
        dsPaths.Add(req.RequestUri!.AbsolutePath);
        if (req.RequestUri.AbsolutePath == "/v1/tools/search")
            return new StringContent("""{"type":"text","results":[{"title":"PixInsight 1.9.3","url":"https://pixinsight.example/193","summary":"GPU gradient correction update","publication_date":"2026-12-20","site_name":"PixInsight"}]}""", Encoding.UTF8, "application/json");
        if (req.RequestUri.AbsolutePath == "/v1/tools/fetch")
            return new StringContent("""{"title":"PixInsight 1.9.3 Release","content":"# PixInsight 1.9.3\nFaster WBPP and Mars gradient model."}""", Encoding.UTF8, "application/json");
        return new StringContent("""{"choices":[{"message":{"content":"ok"}}]}""");
    };
    var dsSearchTool = BuiltInAgentTools.WebSearchTool(http, new WebSearchOptions(WebSearchMode.Auto), dsWeb);
    var dsFetchTool = BuiltInAgentTools.ReadWebPageTool(http, dsWeb);
    var dsSearchRes = await dsSearchTool.RunAsync("""{"queries":["PixInsight 1.9.3"]}""", default);
    var dsFetchRes = await dsFetchTool.RunAsync("""{"urls":["https://pixinsight.example/193"]}""", default);
    Check(dsPaths.Contains("/v1/tools/search") && dsPaths.Contains("/v1/tools/fetch") &&
        dsSearchRes.Succeeded && dsSearchRes.Summary!.Contains("DeepSeek 搜索") && dsSearchRes.Sources![0].Snippet!.Contains("2026-12-20") &&
        dsFetchRes.Succeeded && dsFetchRes.Summary!.Contains("DeepSeek 抓取") && dsFetchRes.Output.Contains("Mars gradient model"),
        "DeepSeek standalone /v1/tools/search and /v1/tools/fetch integrate cleanly with multi-step Agent tools");
}

Console.WriteLine("AI tests passed");

sealed class Fake : HttpMessageHandler
{
    public HttpStatusCode Status = HttpStatusCode.OK;
    public Func<HttpRequestMessage, HttpStatusCode>? StatusFactory;
    public Func<HttpRequestMessage, Uri?>? HeadersFactory;
    public Func<HttpRequestMessage, HttpContent> Reply = null!;
    public string? Path, Auth;
    public string Body = "";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Path = request.RequestUri!.AbsolutePath;
        Auth = request.Headers.Authorization?.ToString();
        Body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        var code = StatusFactory?.Invoke(request) ?? Status;
        var resp = new HttpResponseMessage(code) { Content = Reply(request) };
        if (HeadersFactory?.Invoke(request) is { } loc) resp.Headers.Location = loc;
        return resp;
    }
}

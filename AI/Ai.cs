using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Taiye.AI;

public record Turn(string Role, string Text, string? Image = null, IReadOnlyList<string>? Images = null)
{
    public IReadOnlyList<string> AllImages()
    {
        if (Images is not { Count: > 0 })
            return string.IsNullOrEmpty(Image) ? [] : [Image];
        if (string.IsNullOrEmpty(Image) || Images.Contains(Image))
            return Images;
        var list = new List<string>(Images.Count + 1) { Image };
        list.AddRange(Images);
        return list;
    }
}

public readonly record struct SolveChunk(
    string Text,
    bool IsReasoning = false,
    WebSearchSource? Source = null,
    AgentStepInfo? Step = null,
    TokenUsage? Usage = null);

public sealed class Solver(HttpClient http, string endpoint, string key, Provider provider = Provider.Compatible)
{
    private readonly string baseUrl = provider == Provider.Compatible ? endpoint : provider.Address();

    public DeepSeekWebTools? CreateDeepSeekWebTools() =>
        DeepSeekWebTools.CanUse(provider, baseUrl, key) ? new DeepSeekWebTools(http, baseUrl, key) : null;

    private async Task<HttpResponseMessage> SendAsync(string path, object? body, CancellationToken ct, bool hasEffort = false, bool hasNativeSearch = false)
    {
        ct.ThrowIfCancellationRequested();
        bool geminiCatalog = provider == Provider.Gemini && body is null;
        var address = geminiCatalog ? baseUrl[..^"/openai".Length] : baseUrl;
        if (!Uri.TryCreate(address.Trim().TrimEnd('/') + path, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0 || (!geminiCatalog && uri.Query.Length != 0) || uri.Fragment.Length != 0)
            throw new ArgumentException("请填写有效的 HTTPS API 地址。");
        var token = key.Trim();
        if (token.Length == 0 || token.Any(c => c < 33 || c > 126))
            throw new ArgumentException("请检查 API 密钥。");

        // Automatic exponential backoff for transient rate limits (429) and gateway hiccups (502/503/504).
        const int maxRetries = 2;
        for (int attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, uri);
            if (geminiCatalog) request.Headers.Add("x-goog-api-key", token);
            else request.Headers.Authorization = new("Bearer", token);
            if (body is not null) request.Content = JsonContent.Create(body);
            HttpResponseMessage response;
            try
            {
                response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            }
            catch (HttpRequestException ex) when (attempt < maxRetries && ex.StatusCode is null)
            {
                await Task.Delay(700 * (attempt + 1), ct);
                continue;
            }
            catch (HttpRequestException ex)
            {
                throw new HttpRequestException("连接 AI 服务失败，请检查网络或地址。", null, ex.StatusCode);
            }
            if (response.IsSuccessStatusCode) return response;

            var status = response.StatusCode;
            if (attempt < maxRetries && (int)status is 429 or 502 or 503 or 504)
            {
                response.Dispose();
                await Task.Delay(800 * (attempt + 1), ct);
                continue;
            }

            // Providers may echo credentials in both the error body and reason phrase.
            using var failed = response;
            if ((hasEffort || hasNativeSearch) && (int)status is 400 or 422 or 501)
            {
                using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
                var buffer = new char[8192];
                var count = await reader.ReadBlockAsync(buffer.AsMemory(), ct);
                var snippet = new string(buffer, 0, count);
                if (hasEffort && MentionsEffort(snippet)) throw EffortRejected(status);
                if (hasNativeSearch && NativeWebSearch.MentionsSearchRejection(snippet))
                {
                    bool readUrl = NativeWebSearch.MentionsReadUrl(snippet);
                    throw new WebSearchRejectedException(
                        readUrl ? "当前模型不支持原生网页阅读工具（deepseek_read_url）。" : "当前模型或接口不支持原生联网搜索参数，请切换为「智能联网」或「本地免费搜索」。",
                        status);
                }
            }
            throw new HttpRequestException($"AI 服务请求失败（HTTP {(int)status}）。", null, status);
        }
    }

    private static bool MentionsEffort(string error) =>
        error.Contains("effort", StringComparison.OrdinalIgnoreCase) || error.Contains("思考强度") ||
        error.Contains("thinking", StringComparison.OrdinalIgnoreCase) || error.Contains("reasoning", StringComparison.OrdinalIgnoreCase);

    private static HttpRequestException EffortRejected(System.Net.HttpStatusCode? status = null) =>
        new("服务拒绝了思考强度参数，请检查当前模型支持的档位。", null, status);

    public async Task<string[]> ModelsAsync(CancellationToken ct) =>
        (await CatalogAsync(ct)).Select(model => model.Id).ToArray();

    public async Task<ModelInfo[]> CatalogAsync(CancellationToken ct)
    {
        if (provider == Provider.Gemini) return await GeminiModelsAsync(ct);
        using var response = await SendAsync("/models", null, ct);
        var root = Parse(await response.Content.ReadAsStringAsync(ct));
        if (Field(root, "data").ValueKind != JsonValueKind.Array) throw InvalidReply();
        return root.GetProperty("data").EnumerateArray()
            .Where(item => Field(item,"id") is { ValueKind: JsonValueKind.String } id && !string.IsNullOrWhiteSpace(id.GetString()))
            .Select(item => ModelInfo.FromJson(Field(item,"id").GetString()!,item,provider))
            .DistinctBy(model => model.Id).ToArray();
    }

    private async Task<ModelInfo[]> GeminiModelsAsync(CancellationToken ct)
    {
        var ids = new List<ModelInfo>();
        var pages = new HashSet<string>();
        string? token = null;
        do
        {
            var path = "/models" + (token is null ? "" : "?pageToken=" + Uri.EscapeDataString(token));
            using var response = await SendAsync(path, null, ct);
            var root = Parse(await response.Content.ReadAsStringAsync(ct));
            var models = Field(root, "models");
            if (models.ValueKind != JsonValueKind.Array) throw InvalidReply();
            foreach (var item in models.EnumerateArray())
            {
                var name = Field(item, "name");
                var methods = Field(item, "supportedGenerationMethods");
                if (name.ValueKind != JsonValueKind.String || methods.ValueKind != JsonValueKind.Array ||
                    !methods.EnumerateArray().Any(m => m.ValueKind == JsonValueKind.String && m.GetString() == "generateContent"))
                    continue;
                var id = name.GetString()!;
                if (id.StartsWith("models/", StringComparison.Ordinal)) id = id["models/".Length..];
                if (!string.IsNullOrWhiteSpace(id)) ids.Add(ModelInfo.FromJson(id, item, provider));
            }
            var next = Field(root, "nextPageToken");
            token = next.ValueKind == JsonValueKind.String ? next.GetString() : null;
        } while (!string.IsNullOrEmpty(token) && pages.Add(token));
        return ids.DistinctBy(model => model.Id).ToArray();
    }

    public async Task<ModelInfo> DescribeAsync(ModelInfo model, CancellationToken ct)
    {
        // A missing capability can be described by the per-model endpoint. Never send a completion to probe it.
        if (model.Profile.HasOptions || model.Profile.Supported == false || provider == Provider.Gemini ||
            model.Id is "" or "." or ".." || model.Id.Any(char.IsControl)) return model;
        var path = "/models/" + Uri.EscapeDataString(model.Id);
        using var response = await SendAsync(path, null, ct);
        var root = Parse(await response.Content.ReadAsStringAsync(ct));
        var id = Field(root,"id");
        if (id.ValueKind != JsonValueKind.String || id.GetString() != model.Id) return model;
        return ModelInfo.FromJson(model.Id, root, provider);
    }

    private static object Content(Turn turn)
    {
        var imgs = turn.AllImages();
        if (imgs.Count == 0) return turn.Text;
        var parts = new List<object>(imgs.Count + 1) { new { type = "text", text = turn.Text } };
        foreach (var img in imgs)
            parts.Add(new { type = "image_url", image_url = new { url = img } });
        return parts.ToArray();
    }

    public IAsyncEnumerable<string> SolveAsync(string model, IReadOnlyList<Turn> messages,
        CancellationToken ct, string? effort = null)
    {
        if (effort is not null && (!ModelInfo.IsLevel(effort) || effort == key.Trim()))
            throw new ArgumentException("请选择有效的思考强度。", nameof(effort));
        var profile = effort == null ? ReasoningProfile.Unknown : new ReasoningProfile { Levels = [new(effort,effort)] };
        return SolveAsync(new ModelInfo(model, profile), messages, ct, new ReasoningSelection(effort));
    }

    public async IAsyncEnumerable<string> SolveAsync(ModelInfo model, IReadOnlyList<Turn> messages,
        [EnumeratorCancellation] CancellationToken ct, ReasoningSelection reasoning)
    {
        await foreach (var chunk in SolveStreamAsync(model, messages, ct, reasoning))
            if (!chunk.IsReasoning && chunk.Text.Length > 0) yield return chunk.Text;
    }

    public async Task<string> TranscribeAsync(byte[] wavAudio, CancellationToken ct, string model = "whisper-1")
    {
        ct.ThrowIfCancellationRequested();
        var address = provider == Provider.Gemini ? baseUrl[..^"/openai".Length] : baseUrl;
        if (!Uri.TryCreate(address.Trim().TrimEnd('/') + "/audio/transcriptions", UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0)
            throw new ArgumentException("请填写有效的 HTTPS API 地址。");
        var token = key.Trim();
        if (token.Length == 0 || token.Any(c => c < 33 || c > 126))
            throw new ArgumentException("请检查 API 密钥。");
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(wavAudio);
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/wav");
        form.Add(fileContent, "file", "voice.wav");
        form.Add(new StringContent(model), "model");
        using var req = new HttpRequestMessage(HttpMethod.Post, uri) { Content = form };
        req.Headers.Authorization = new("Bearer", token);
        using var resp = await http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"语音识别接口不可用（HTTP {(int)resp.StatusCode}）。", null, resp.StatusCode);
        var root = Parse(await resp.Content.ReadAsStringAsync(ct));
        return TextOf(Field(root, "text"))?.Trim() ?? "";
    }

    public async Task<byte[]> SpeakAsync(string text, CancellationToken ct, string model = "tts-1", string voice = "alloy")
    {
        using var response = await SendAsync("/audio/speech", new
        {
            model,
            input = text,
            voice,
            response_format = "wav"
        }, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    public async IAsyncEnumerable<SolveChunk> SolveStreamAsync(ModelInfo model, IReadOnlyList<Turn> messages,
        [EnumeratorCancellation] CancellationToken ct, ReasoningSelection reasoning, WebSearchOptions? webSearch = null)
    {
        await foreach (var chunk in SolveAgentAsync(model, messages, ct, reasoning, webSearch, tools: null, maxSteps: 1))
            yield return chunk;
    }

    // Full multi-step ReAct Agentic Tool Loop: streams reasoning & text, executes client/MCP tools when called,
    // feeds tool observations back to the model across iterations, tracks sources & token usage, and degrades gracefully
    // if an endpoint rejects client function tools.
    public async IAsyncEnumerable<SolveChunk> SolveAgentAsync(
        ModelInfo model,
        IReadOnlyList<Turn> messages,
        [EnumeratorCancellation] CancellationToken ct,
        ReasoningSelection reasoning,
        WebSearchOptions? webSearch = null,
        IReadOnlyList<AgentTool>? tools = null,
        int maxSteps = 6,
        Func<AgentApprovalRequest, CancellationToken, Task<ApprovalDecision>>? approveTool = null)
    {
        if (string.IsNullOrWhiteSpace(model.Id)) throw new ArgumentException("请先选择或输入模型名称。");
        if (model.Id == key.Trim() || reasoning.Level == key.Trim() || reasoning.Mode == key.Trim())
            throw new ArgumentException("请检查模型设置。");

        var toolMap = (tools ?? []).ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
        bool clientToolsEnabled = toolMap.Count > 0;
        // DeepSeek Harness architecture: in Auto mode when client Agent `web_search` is available,
        // run web search through the visible multi-step client ReAct tool loop (`web_search` + `read_webpage`)
        // instead of sending opaque server-side `deepseek_web_search` that hides tool calls inside one server pass.
        // Reserve server-side native search for explicit `WebSearchMode.Native` or when no client `web_search` tool exists.
        bool clientHandlesWebSearch = clientToolsEnabled && webSearch?.Mode == WebSearchMode.Auto && toolMap.ContainsKey("web_search");
        bool useNativeSearch = webSearch?.Mode == WebSearchMode.Native ||
                               (webSearch?.Mode == WebSearchMode.Auto && !clientHandlesWebSearch);
        bool nativeFallbackAllowed = webSearch?.Mode == WebSearchMode.Auto;
        var wireMessages = messages.Select(t => (object)new { role = t.Role, content = Content(t) }).ToList();
        var seenSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sessionAllowedTools = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int totalPromptTokens = 0, totalCompletionTokens = 0;
        bool sawRealUsage = false;
        var totalAnswerChars = 0;

        Dictionary<string, object> BuildBody(bool minimalDeepSeek, bool includeNativeSearch, bool includeClientTools, out bool hasEffort, out bool usedReadUrl)
        {
            var dict = new Dictionary<string, object>
            {
                ["model"] = model.Id,
                ["messages"] = wireMessages,
                ["stream"] = true
            };
            model.Profile.Apply(dict, provider, reasoning);
            hasEffort = dict.Count > 3;
            usedReadUrl = false;
            var mergedTools = new List<object>();
            if (includeNativeSearch)
            {
                var (_, readUrl) = NativeWebSearch.Apply(dict, provider, baseUrl, model.Id, minimalDeepSeek);
                usedReadUrl = readUrl;
                if (dict.TryGetValue("tools", out var existingTools) && existingTools is object[] arr)
                {
                    mergedTools.AddRange(arr);
                    dict.Remove("tools");
                }
            }
            if (includeClientTools && toolMap.Count > 0)
            {
                foreach (var tool in toolMap.Values)
                    mergedTools.Add(tool.ToWireTool());
            }
            if (mergedTools.Count > 0)
                dict["tools"] = mergedTools.ToArray();
            return dict;
        }

        int stepsLimit = Math.Clamp(maxSteps, 1, 12);
        for (int step = 0; step < stepsLimit; step++)
        {
            ct.ThrowIfCancellationRequested();
            bool includeClient = clientToolsEnabled && step < stepsLimit - 1;
            var body = BuildBody(minimalDeepSeek: false, useNativeSearch, includeClient, out bool hasEffort, out bool usedReadUrl);
            HttpResponseMessage response;
            try
            {
                response = await SendAsync("/chat/completions", body, ct, hasEffort, useNativeSearch || includeClient);
            }
            catch (WebSearchRejectedException ex) when (usedReadUrl && ex.Message.Contains("deepseek_read_url", StringComparison.Ordinal))
            {
                body = BuildBody(minimalDeepSeek: true, useNativeSearch, includeClient, out hasEffort, out _);
                try
                {
                    response = await SendAsync("/chat/completions", body, ct, hasEffort, useNativeSearch || includeClient);
                }
                catch (HttpRequestException) when (includeClient && nativeFallbackAllowed)
                {
                    // Gateway does not allow mixing server-side native search with client function tools:
                    // preserve client Agent tools (which include web_search + math_verify + memory + MCP)!
                    useNativeSearch = false;
                    body = BuildBody(minimalDeepSeek: false, includeNativeSearch: false, includeClientTools: true, out hasEffort, out _);
                    response = await SendAsync("/chat/completions", body, ct, hasEffort, hasNativeSearch: false);
                }
            }
            catch (HttpRequestException) when (includeClient && !useNativeSearch)
            {
                // Endpoint rejected client function tools: gracefully disable client tools.
                // In Auto mode, fall back to provider-native search if supported, else plain completion.
                clientToolsEnabled = false;
                if (nativeFallbackAllowed && webSearch?.Mode == WebSearchMode.Auto)
                {
                    useNativeSearch = true;
                    body = BuildBody(minimalDeepSeek: false, includeNativeSearch: true, includeClientTools: false, out hasEffort, out usedReadUrl);
                    try
                    {
                        response = await SendAsync("/chat/completions", body, ct, hasEffort, hasNativeSearch: true);
                    }
                    catch (WebSearchRejectedException ex2) when (usedReadUrl && ex2.Message.Contains("deepseek_read_url", StringComparison.Ordinal))
                    {
                        body = BuildBody(minimalDeepSeek: true, includeNativeSearch: true, includeClientTools: false, out hasEffort, out _);
                        response = await SendAsync("/chat/completions", body, ct, hasEffort, hasNativeSearch: true);
                    }
                    catch (HttpRequestException)
                    {
                        useNativeSearch = false;
                        body = BuildBody(minimalDeepSeek: false, includeNativeSearch: false, includeClientTools: false, out hasEffort, out _);
                        response = await SendAsync("/chat/completions", body, ct, hasEffort, hasNativeSearch: false);
                    }
                }
                else
                {
                    body = BuildBody(minimalDeepSeek: false, includeNativeSearch: false, includeClientTools: false, out hasEffort, out _);
                    response = await SendAsync("/chat/completions", body, ct, hasEffort, hasNativeSearch: false);
                }
            }
            catch (HttpRequestException) when (includeClient && useNativeSearch)
            {
                if (nativeFallbackAllowed)
                {
                    // In Auto mode, prefer keeping client Agent tools (math_verify, web_search, read_webpage, memory, MCP)
                    // when mixing native server search tools + client function tools is rejected by the API gateway.
                    useNativeSearch = false;
                    try
                    {
                        body = BuildBody(minimalDeepSeek: false, includeNativeSearch: false, includeClientTools: true, out hasEffort, out _);
                        response = await SendAsync("/chat/completions", body, ct, hasEffort, hasNativeSearch: false);
                    }
                    catch (HttpRequestException)
                    {
                        clientToolsEnabled = false;
                        body = BuildBody(minimalDeepSeek: false, includeNativeSearch: false, includeClientTools: false, out hasEffort, out _);
                        response = await SendAsync("/chat/completions", body, ct, hasEffort, hasNativeSearch: false);
                    }
                }
                else
                {
                    // In explicit Native-only mode, retry once without client tools so native search still works.
                    clientToolsEnabled = false;
                    body = BuildBody(minimalDeepSeek: false, includeNativeSearch: true, includeClientTools: false, out hasEffort, out usedReadUrl);
                    try
                    {
                        response = await SendAsync("/chat/completions", body, ct, hasEffort, hasNativeSearch: true);
                    }
                    catch (WebSearchRejectedException ex2) when (usedReadUrl && ex2.Message.Contains("deepseek_read_url", StringComparison.Ordinal))
                    {
                        body = BuildBody(minimalDeepSeek: true, includeNativeSearch: true, includeClientTools: false, out hasEffort, out _);
                        response = await SendAsync("/chat/completions", body, ct, hasEffort, hasNativeSearch: true);
                    }
                }
            }

            using var ownedResponse = response;
            using var reader = new StreamReader(await ownedResponse.Content.ReadAsStreamAsync(ct));
            bool answered = false, completed = false;
            var thinkSplitter = new ThinkTagSplitter();
            var toolArgs = new Dictionary<int, (string Id, string Name, StringBuilder Args)>();
            var announcedTools = new HashSet<int>();
            var stepAssistantText = new StringBuilder();
            var stepReasoningText = new StringBuilder();
            bool announcedServerSearch = false;

            while (await reader.ReadLineAsync(ct) is { } line)
            {
                ct.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith(':')) continue;
                if (line.TrimStart().StartsWith('{'))
                {
                    var json = line + "\n" + await reader.ReadToEndAsync(ct);
                    var doc = Parse(json);
                    if (ExtractUsage(doc) is { } u) { sawRealUsage = true; totalPromptTokens += u.PromptTokens; totalCompletionTokens += u.CompletionTokens; }
                    var (thought, answer) = Extract(doc, "message", useNativeSearch);
                    var foundSources = NativeWebSearch.ExtractSources(doc, "message");
                    if (foundSources.Count > 0 && !announcedServerSearch)
                    {
                        announcedServerSearch = true;
                        yield return new SolveChunk("", Step: new AgentStepInfo("native_web_search", "模型原生联网", $"已检索到 {foundSources.Count} 篇参考来源", InProgress: false, Succeeded: true));
                    }
                    foreach (var src in foundSources)
                        if (seenSources.Add(src.Url))
                            yield return new SolveChunk("", IsReasoning: false, Source: src);
                    if (!string.IsNullOrEmpty(thought))
                    {
                        stepReasoningText.Append(thought);
                        yield return new SolveChunk(thought, IsReasoning: true);
                    }
                    if (answer is { Length: > 0 })
                    {
                        foreach (var piece in thinkSplitter.Feed(answer))
                        {
                            if (piece.IsReasoning) stepReasoningText.Append(piece.Text);
                            else if (!string.IsNullOrWhiteSpace(piece.Text)) { answered = true; stepAssistantText.Append(piece.Text); totalAnswerChars += piece.Text.Length; }
                            yield return piece;
                        }
                        foreach (var piece in thinkSplitter.Flush())
                        {
                            if (piece.IsReasoning) stepReasoningText.Append(piece.Text);
                            else if (!string.IsNullOrWhiteSpace(piece.Text)) { answered = true; stepAssistantText.Append(piece.Text); totalAnswerChars += piece.Text.Length; }
                            yield return piece;
                        }
                    }
                    CollectToolCalls(doc, "message", toolArgs);
                    completed = true;
                    break;
                }
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                var data = line[5..].Trim();
                if (data == "[DONE]") { completed = true; break; }
                if (data.Length == 0) continue;
                var root = Parse(data);
                if (ExtractUsage(root) is { } su) { sawRealUsage = true; totalPromptTokens = Math.Max(totalPromptTokens, su.PromptTokens); totalCompletionTokens = Math.Max(totalCompletionTokens, su.CompletionTokens); }
                var choices = Field(root, "choices");
                if (choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0 &&
                    Field(choices[0], "finish_reason").ValueKind == JsonValueKind.String) completed = true;
                var (reasonChunk, contentChunk) = Extract(root, "delta", useNativeSearch);
                var deltaSources = NativeWebSearch.ExtractSources(root, "delta");
                var serverStep = ExtractServerToolDelta(root);
                if (serverStep is { } sv)
                {
                    announcedServerSearch = true;
                    yield return new SolveChunk("", Step: sv);
                }
                if (deltaSources.Count > 0 && !announcedServerSearch)
                {
                    announcedServerSearch = true;
                    yield return new SolveChunk("", Step: new AgentStepInfo("native_web_search", "模型原生联网", "模型已调用内置联网搜索并获取引用", InProgress: false, Succeeded: true));
                }
                foreach (var src in deltaSources)
                    if (seenSources.Add(src.Url))
                        yield return new SolveChunk("", IsReasoning: false, Source: src);
                CollectToolCalls(root, "delta", toolArgs);
                // Show live tool-calling status immediately as soon as the model starts emitting a tool call name.
                foreach (var (idx, (tId, tName, _)) in toolArgs)
                {
                    if (tName.Length > 0 && toolMap.TryGetValue(tName, out var foundTool) && announcedTools.Add(idx))
                    {
                        var callId = string.IsNullOrWhiteSpace(tId) ? $"call_{step}_{idx}" : tId;
                        yield return new SolveChunk("", Step: new AgentStepInfo(
                            tName, foundTool.DisplayLabel, "正在准备参数…", InProgress: true, BatchId: step + 1, CallId: callId));
                    }
                }
                if (!string.IsNullOrEmpty(reasonChunk))
                {
                    stepReasoningText.Append(reasonChunk);
                    yield return new SolveChunk(reasonChunk, IsReasoning: true);
                }
                if (!string.IsNullOrEmpty(contentChunk))
                {
                    foreach (var piece in thinkSplitter.Feed(contentChunk))
                    {
                        if (piece.IsReasoning) stepReasoningText.Append(piece.Text);
                        else { answered = true; stepAssistantText.Append(piece.Text); totalAnswerChars += piece.Text.Length; }
                        yield return piece;
                    }
                }
            }
            foreach (var piece in thinkSplitter.Flush())
            {
                if (piece.IsReasoning) stepReasoningText.Append(piece.Text);
                else { answered = true; stepAssistantText.Append(piece.Text); totalAnswerChars += piece.Text.Length; }
                yield return piece;
            }

            // Separate executable agent/MCP tools from UI widget fence tools.
            var executableCalls = toolArgs.OrderBy(kv => kv.Key)
                .Select(kv => (Idx: kv.Key,
                               Id: string.IsNullOrWhiteSpace(kv.Value.Id) ? $"call_{step}_{kv.Key}" : kv.Value.Id,
                               Name: kv.Value.Name,
                               Args: kv.Value.Args.ToString().Trim()))
                .Where(c => c.Name.Length > 0 && toolMap.ContainsKey(c.Name))
                .ToList();

            if (executableCalls.Count > 0 && step < stepsLimit - 1)
            {
                // Preserve reasoning_content when present (required by DeepSeek/Qwen/Kimi thinking models on tool-call turns).
                var assistantMsg = new Dictionary<string, object?>
                {
                    ["role"] = "assistant",
                    ["content"] = stepAssistantText.Length > 0 ? stepAssistantText.ToString() : null,
                    ["tool_calls"] = executableCalls.Select(c => new
                    {
                        id = c.Id,
                        type = "function",
                        function = new { name = c.Name, arguments = c.Args.Length == 0 ? "{}" : c.Args }
                    }).ToArray()
                };
                if (stepReasoningText.Length > 0)
                    assistantMsg["reasoning_content"] = stepReasoningText.ToString();
                wireMessages.Add(assistantMsg);

                int batchId = step + 1;
                var approvedCalls = new List<(int Idx, string Id, string Name, string RawArgs, AgentTool Tool, string InputSummary, string? ApprovalStatus)>();

                // Evaluate Human-in-the-Loop approval gate sequentially for any tool requiring permission (DeepSeek Harness / OpenCode pattern).
                foreach (var call in executableCalls)
                {
                    var tool = toolMap[call.Name];
                    var rawArgs = call.Args.Length == 0 ? "{}" : call.Args;
                    var inputSummary = BuiltInAgentTools.FormatInputSummary(call.Name, rawArgs);
                    string? approvalState = null;

                    if (tool.RequiresApproval && approveTool != null && !sessionAllowedTools.Contains(tool.Name))
                    {
                        yield return new SolveChunk("", Step: new AgentStepInfo(
                            call.Name, tool.DisplayLabel, "等待用户审批…",
                            InProgress: true, BatchId: batchId,
                            Input: string.IsNullOrEmpty(inputSummary) ? rawArgs : inputSummary,
                            RawInput: rawArgs, ApprovalStatus: "pending", CallId: call.Id));

                        var decision = await approveTool(new AgentApprovalRequest(call.Name, tool.DisplayLabel, inputSummary, rawArgs), ct);
                        if (decision == ApprovalDecision.Deny)
                        {
                            const string deniedMsg = "用户拒绝执行此工具，请尊重用户选择，改用其他方式或直接向用户说明。";
                            yield return new SolveChunk("", Step: new AgentStepInfo(
                                call.Name, tool.DisplayLabel, "已由用户拒绝",
                                InProgress: false, Succeeded: false,
                                Detail: deniedMsg,
                                Input: string.IsNullOrEmpty(inputSummary) ? rawArgs : inputSummary,
                                BatchId: batchId, RawInput: rawArgs, ApprovalStatus: "denied", CallId: call.Id));
                            wireMessages.Add(new { role = "tool", tool_call_id = call.Id, content = deniedMsg });
                            continue;
                        }
                        if (decision == ApprovalDecision.AllowAlways)
                            sessionAllowedTools.Add(tool.Name);
                        approvalState = decision == ApprovalDecision.AllowAlways ? "allowed-always" : "allowed-once";
                    }

                    yield return new SolveChunk("", Step: new AgentStepInfo(
                        call.Name,
                        tool.DisplayLabel,
                        string.IsNullOrEmpty(inputSummary) ? $"正在执行 {tool.DisplayLabel}…" : inputSummary,
                        InProgress: true,
                        BatchId: batchId,
                        Input: string.IsNullOrEmpty(inputSummary) ? rawArgs : inputSummary,
                        RawInput: rawArgs,
                        ApprovalStatus: approvalState,
                        CallId: call.Id));
                    approvedCalls.Add((call.Idx, call.Id, call.Name, rawArgs, tool, inputSummary, approvalState));
                }

                // Execute all approved tools concurrently (parallel fan-out) and record exact elapsed milliseconds per tool.
                var execTasks = approvedCalls.Select(async item =>
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var res = await item.Tool.RunAsync(item.RawArgs, ct);
                    sw.Stop();
                    return (item, res, (int)sw.ElapsedMilliseconds);
                }).ToArray();

                var results = await Task.WhenAll(execTasks);
                foreach (var (item, res, elapsedMs) in results)
                {
                    if (res.Sources is { Count: > 0 })
                    {
                        foreach (var src in res.Sources)
                            if (seenSources.Add(src.Url))
                                yield return new SolveChunk("", Source: src);
                    }
                    yield return new SolveChunk("", Step: new AgentStepInfo(
                        item.Name,
                        item.Tool.DisplayLabel,
                        res.Summary ?? (res.Succeeded ? "已完成" : "执行失败"),
                        InProgress: false,
                        Succeeded: res.Succeeded,
                        Detail: BuiltInAgentTools.MiddleTruncate(res.Output, 1400),
                        Input: string.IsNullOrEmpty(item.InputSummary) ? item.RawArgs : item.InputSummary,
                        ElapsedMs: elapsedMs,
                        BatchId: batchId,
                        RawInput: item.RawArgs,
                        ApprovalStatus: item.ApprovalStatus,
                        CallId: item.Id,
                        Sources: res.Sources));

                    wireMessages.Add(new
                    {
                        role = "tool",
                        tool_call_id = item.Id,
                        content = res.Output
                    });
                }
                continue;
            }

            foreach (var block in FormatToolCallBlocks(toolArgs))
            {
                answered = true;
                totalAnswerChars += block.Length;
                yield return new SolveChunk(block, IsReasoning: false);
            }
            if (!answered || !completed) throw InvalidReply();

            if (sawRealUsage)
            {
                yield return new SolveChunk("", Usage: new TokenUsage(totalPromptTokens, totalCompletionTokens, totalPromptTokens + totalCompletionTokens, Estimated: false));
            }
            else
            {
                int estPrompt = ContextManager.EstimateTotalTokens(messages);
                int estComp = Math.Max(1, totalAnswerChars / 2);
                yield return new SolveChunk("", Usage: new TokenUsage(estPrompt, estComp, estPrompt + estComp, Estimated: true));
            }
            yield break;
        }
    }

    private static AgentStepInfo? ExtractServerToolDelta(JsonElement root)
    {
        var choices = Field(root, "choices");
        if (choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0) return null;
        var delta = Field(choices[0], "delta");
        if (delta.ValueKind != JsonValueKind.Object) return null;
        var serverTool = Field(delta, "server_tool_use");
        if (serverTool.ValueKind != JsonValueKind.Object) serverTool = Field(delta, "web_search_call");
        if (serverTool.ValueKind == JsonValueKind.Object)
        {
            var name = TextOf(Field(serverTool, "name")) ?? TextOf(Field(serverTool, "type")) ?? "deepseek_web_search";
            bool isRead = name.Contains("read", StringComparison.OrdinalIgnoreCase) || name.Contains("fetch", StringComparison.OrdinalIgnoreCase);
            var input = Field(serverTool, "input");
            string summary = isRead ? "正在读取网页链接…" : "正在执行模型内置联网搜索…";
            if (input.ValueKind == JsonValueKind.Object)
            {
                if (TextOf(Field(input, "query")) is { Length: > 0 } q) summary = $"检索「{q}」";
                else if (TextOf(Field(input, "url")) is { Length: > 0 } u) summary = u;
            }
            var status = TextOf(Field(serverTool, "status"));
            bool done = status is "completed" or "done";
            return new AgentStepInfo("native_web_search", isRead ? "模型内置读网页" : "模型内置搜索", summary, InProgress: !done, Succeeded: true);
        }
        var searching = Field(delta, "searching");
        if (searching.ValueKind == JsonValueKind.True)
            return new AgentStepInfo("native_web_search", "模型内置搜索", "正在执行模型内置联网搜索…", InProgress: true, Succeeded: true);
        return null;
    }

    private static TokenUsage? ExtractUsage(JsonElement root)
    {
        var u = Field(root, "usage");
        if (u.ValueKind != JsonValueKind.Object) return null;
        int prompt = Field(u, "prompt_tokens") is { ValueKind: JsonValueKind.Number } p && p.TryGetInt32(out var pv) ? pv : 0;
        int comp = Field(u, "completion_tokens") is { ValueKind: JsonValueKind.Number } c && c.TryGetInt32(out var cv) ? cv : 0;
        int total = Field(u, "total_tokens") is { ValueKind: JsonValueKind.Number } t && t.TryGetInt32(out var tv) ? tv : prompt + comp;
        return total > 0 ? new TokenUsage(prompt, comp, total, Estimated: false) : null;
    }

    private static void CollectToolCalls(JsonElement root, string kind, Dictionary<int, (string Id, string Name, StringBuilder Args)> acc)
    {
        var choices = Field(root, "choices");
        if (choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0) return;
        var calls = Field(Field(choices[0], kind), "tool_calls");
        if (calls.ValueKind != JsonValueKind.Array) return;
        int fallbackIdx = 0;
        foreach (var call in calls.EnumerateArray())
        {
            int idx = Field(call, "index") is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out var i) ? i : fallbackIdx++;
            var id = TextOf(Field(call, "id")) ?? "";
            var fn = Field(call, "function");
            var name = TextOf(Field(fn, "name")) ?? "";
            var args = TextOf(Field(fn, "arguments")) ?? "";
            if (!acc.TryGetValue(idx, out var entry))
                acc[idx] = entry = (id, name, new StringBuilder());
            else
            {
                if (entry.Id.Length == 0 && id.Length > 0) entry = (id, entry.Name, entry.Args);
                if (entry.Name.Length == 0 && name.Length > 0) entry = (entry.Id, name, entry.Args);
                acc[idx] = entry;
            }
            if (args.Length > 0) entry.Args.Append(args);
        }
    }

    private static IEnumerable<string> FormatToolCallBlocks(Dictionary<int, (string Id, string Name, StringBuilder Args)> acc)
    {
        foreach (var (_, (_, name, args)) in acc.OrderBy(kv => kv.Key))
        {
            var payload = args.ToString().Trim();
            if (payload.Length == 0) continue;
            var fence = name.ToLowerInvariant() switch
            {
                "render_plot" or "plot_function" => "taiye-plot",
                "render_svg" or "draw_svg" => "svg",
                "create_quiz" or "generate_quiz" => "taiye-quiz",
                "create_flashcards" => "taiye-flashcards",
                "render_timeline" => "taiye-timeline",
                "create_calculator" => "taiye-calc",
                "render_table" => "taiye-table",
                _ => null
            };
            if (fence == null) continue;
            if (fence == "svg" && payload.StartsWith('{'))
            {
                try
                {
                    var svg = TextOf(Field(Parse(payload), "svg"));
                    if (!string.IsNullOrWhiteSpace(svg)) payload = svg;
                }
                catch { }
            }
            yield return $"\n```{fence}\n{payload}\n```\n";
        }
    }

    private static (string? Reasoning, string? Content) Extract(JsonElement root, string kind, bool hasNativeSearch = false)
    {
        var error = Field(root, "error");
        if (error.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
        {
            var errText = error.ToString();
            if (MentionsEffort(errText)) throw EffortRejected();
            if (hasNativeSearch && NativeWebSearch.MentionsSearchRejection(errText))
                throw new WebSearchRejectedException("当前模型或接口不支持原生联网搜索参数，请切换为「智能联网」或「本地免费搜索」。");
        }
        var choices = Field(root, "choices");
        if (choices.ValueKind != JsonValueKind.Array) throw InvalidReply();
        if (choices.GetArrayLength() == 0) return (null, null);
        var container = Field(choices[0], kind);
        var content = ExtractContent(Field(container, "content"));
        var reasoning = ExtractReasoning(container);
        return (reasoning, content);
    }

    private static string? ExtractContent(JsonElement content)
    {
        if (content.ValueKind == JsonValueKind.String) return content.GetString();
        if (content.ValueKind == JsonValueKind.Array)
        {
            var sb = new StringBuilder();
            foreach (var part in content.EnumerateArray())
            {
                if (part.ValueKind == JsonValueKind.String)
                    sb.Append(part.GetString());
                else if (part.ValueKind == JsonValueKind.Object && TextOf(Field(part, "text")) is { Length: > 0 } text)
                    sb.Append(text);
            }
            return sb.Length > 0 ? sb.ToString() : null;
        }
        return null;
    }

    private static string? ExtractReasoning(JsonElement container)
    {
        // Supports DeepSeek/Qwen reasoning_content, OpenRouter reasoning & reasoning_details summaries,
        // Anthropic/proxy thinking, and Gemini thought fields.
        if (TextOf(Field(container, "reasoning_content")) is { Length: > 0 } rc) return rc;
        if (TextOf(Field(container, "thinking")) is { Length: > 0 } th) return th;
        if (TextOf(Field(container, "reasoning_summary")) is { Length: > 0 } rs) return rs;
        var reasoning = Field(container, "reasoning");
        if (TextOf(reasoning) is { Length: > 0 } r) return r;
        if (reasoning.ValueKind == JsonValueKind.Object)
        {
            var inner = TextOf(Field(reasoning, "summary")) ?? TextOf(Field(reasoning, "text")) ?? TextOf(Field(reasoning, "content"));
            if (!string.IsNullOrEmpty(inner)) return inner;
        }
        var details = Field(container, "reasoning_details");
        if (details.ValueKind == JsonValueKind.Array)
        {
            var sb = new StringBuilder();
            foreach (var item in details.EnumerateArray())
            {
                var part = TextOf(item) ?? TextOf(Field(item, "summary")) ?? TextOf(Field(item, "text"));
                if (!string.IsNullOrEmpty(part)) sb.Append(part);
            }
            if (sb.Length > 0) return sb.ToString();
        }
        var extra = Field(Field(container, "extra_content"), "google");
        if (TextOf(Field(extra, "thought")) is { Length: > 0 } gt) return gt;
        return null;
    }

    private static string? TextOf(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static JsonElement Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static JsonElement Parse(string data)
    {
        try { return JsonSerializer.Deserialize<JsonElement>(data); }
        catch (JsonException) { throw InvalidReply(); }
    }

    private static InvalidDataException InvalidReply() => new("AI 服务未返回有效结果，请检查模型或重试。");

    // Splits inline <think>...</think> blocks cleanly even when tags span multiple SSE chunks.
    private sealed class ThinkTagSplitter
    {
        private const string OpenTag = "<think>";
        private const string CloseTag = "</think>";
        private readonly StringBuilder pending = new();
        private bool inThink;

        public IEnumerable<SolveChunk> Feed(string text)
        {
            pending.Append(text);
            return Drain(final: false);
        }

        public IEnumerable<SolveChunk> Flush() => Drain(final: true);

        private List<SolveChunk> Drain(bool final)
        {
            var output = new List<SolveChunk>();
            while (pending.Length > 0)
            {
                var current = pending.ToString();
                var target = inThink ? CloseTag : OpenTag;
                int idx = current.IndexOf(target, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    if (idx > 0)
                        output.Add(new SolveChunk(current[..idx], inThink));
                    pending.Remove(0, idx + target.Length);
                    inThink = !inThink;
                    continue;
                }
                if (final)
                {
                    output.Add(new SolveChunk(current, inThink));
                    pending.Clear();
                    break;
                }
                int keep = PartialSuffixLength(current, target);
                int emit = current.Length - keep;
                if (emit > 0)
                {
                    output.Add(new SolveChunk(current[..emit], inThink));
                    pending.Remove(0, emit);
                }
                break;
            }
            return output;
        }

        private static int PartialSuffixLength(string text, string tag)
        {
            int max = Math.Min(text.Length, tag.Length - 1);
            for (int len = max; len > 0; len--)
                if (text.AsSpan(text.Length - len).Equals(tag.AsSpan(0, len), StringComparison.OrdinalIgnoreCase))
                    return len;
            return 0;
        }
    }
}

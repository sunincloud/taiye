using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Taiye.AI;

public enum WebSearchMode
{
    Off = 0,
    Auto = 1,
    Native = 2,
    Local = 3
}

public enum LocalSearchEngine
{
    Auto = 0,
    Bing = 1,
    DuckDuckGo = 2,
    Searxng = 3
}

public sealed record WebSearchOptions(
    WebSearchMode Mode = WebSearchMode.Off,
    LocalSearchEngine LocalEngine = LocalSearchEngine.Auto,
    string? SearxngUrl = null,
    bool FetchPages = true,
    int MaxResults = 5)
{
    public static readonly WebSearchOptions Disabled = new(WebSearchMode.Off);
    public bool Enabled => Mode != WebSearchMode.Off;
}

public sealed record WebSearchSource(
    string Title,
    string Url,
    string? Snippet = null,
    string? Engine = null);

public sealed record WebSearchResult(
    string Query,
    IReadOnlyList<WebSearchSource> Sources,
    string ContextPrompt,
    string EngineSummary);

public sealed class WebSearchRejectedException(string message, HttpStatusCode? statusCode = null)
    : HttpRequestException(message, null, statusCode);

public static class NativeWebSearch
{
    public static string DescribeProfile(Provider provider, string endpoint, string modelId)
    {
        var kind = DetectKind(provider, endpoint, modelId);
        return kind switch
        {
            NativeKind.DeepSeek => "DeepSeek 原生联网",
            NativeKind.OpenAI => "OpenAI 原生联网",
            NativeKind.Gemini => "Gemini Google 搜索",
            NativeKind.Qwen => "通义千问联网搜索",
            NativeKind.Zhipu => "智谱联网搜索",
            NativeKind.OpenRouter => "OpenRouter 联网插件",
            NativeKind.Moonshot => "Kimi 原生联网",
            NativeKind.Xai => "Grok 原生联网",
            _ => "模型原生联网"
        };
    }

    internal static (string Label, bool UsedDeepSeekReadUrl) Apply(
        Dictionary<string, object> body,
        Provider provider,
        string endpoint,
        string modelId,
        bool minimalDeepSeek = false)
    {
        var kind = DetectKind(provider, endpoint, modelId);
        switch (kind)
        {
            case NativeKind.DeepSeek:
                body["tools"] = minimalDeepSeek
                    ? new object[] { new { type = "deepseek_web_search" } }
                    : new object[] { new { type = "deepseek_web_search" }, new { type = "deepseek_read_url" } };
                return ("DeepSeek 原生联网", !minimalDeepSeek);

            case NativeKind.OpenAI:
                body["web_search_options"] = new Dictionary<string, object>();
                return ("OpenAI 原生联网", false);

            case NativeKind.Gemini:
                MergeNested(body, ["extra_body", "google", "tools"],
                    new object[] { new Dictionary<string, object> { ["google_search"] = new Dictionary<string, object>() } });
                return ("Gemini Google 搜索", false);

            case NativeKind.Qwen:
                body["enable_search"] = true;
                return ("通义千问联网搜索", false);

            case NativeKind.Zhipu:
                body["tools"] = new object[]
                {
                    new
                    {
                        type = "web_search",
                        web_search = new { enable = true, search_result = true }
                    }
                };
                return ("智谱联网搜索", false);

            case NativeKind.OpenRouter:
                body["plugins"] = new object[] { new { id = "web" } };
                return ("OpenRouter 联网插件", false);

            case NativeKind.Moonshot:
                body["tools"] = new object[]
                {
                    new
                    {
                        type = "builtin_function",
                        function = new { name = "$web_search" }
                    }
                };
                return ("Kimi 原生联网", false);

            case NativeKind.Xai:
                body["search_parameters"] = new Dictionary<string, object>
                {
                    ["mode"] = "auto",
                    ["return_citations"] = true
                };
                return ("Grok 原生联网", false);

            default:
                body["web_search_options"] = new Dictionary<string, object>();
                return ("模型原生联网", false);
        }
    }

    internal static bool MentionsReadUrl(string error) =>
        error.Contains("read_url", StringComparison.OrdinalIgnoreCase);

    internal static bool MentionsSearchRejection(string error) =>
        error.Contains("web_search", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("deepseek_web_search", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("deepseek_read_url", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("enable_search", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("google_search", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("search_parameters", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("builtin_function", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("plugins", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("extra_body", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("tool", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("search", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("unknown", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("unrecognized", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("unsupported", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("not supported", StringComparison.OrdinalIgnoreCase);

    internal static IReadOnlyList<WebSearchSource> ExtractSources(JsonElement root, string kind)
    {
        var list = new List<WebSearchSource>();
        // Root-level citations (Perplexity / OpenRouter / Grok / Qwen / custom gateways)
        CollectCitationsArray(Field(root, "citations"), list, "原生联网");
        CollectSearchResultsArray(Field(root, "search_results"), list, "原生联网");
        CollectSearchResultsArray(Field(root, "web_search_results"), list, "原生联网");
        CollectSearchResultsArray(Field(Field(root, "search_info"), "search_results"), list, "原生联网");
        CollectGroundingMetadata(Field(root, "grounding_metadata"), list, "Google 搜索");

        var choices = Field(root, "choices");
        if (choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
        {
            var choice = choices[0];
            CollectSearchResultsArray(Field(Field(choice, "search_info"), "search_results"), list, "原生联网");
            CollectGroundingMetadata(Field(choice, "grounding_metadata"), list, "Google 搜索");

            var container = Field(choice, kind);
            CollectCitationsArray(Field(container, "citations"), list, "原生联网");
            CollectAnnotationsArray(Field(container, "annotations"), list, "原生联网");
            CollectGroundingMetadata(Field(container, "grounding_metadata"), list, "Google 搜索");
            CollectGroundingMetadata(Field(Field(Field(container, "extra_content"), "google"), "grounding_metadata"), list, "Google 搜索");

            var content = Field(container, "content");
            if (content.ValueKind == JsonValueKind.Array)
            {
                foreach (var block in content.EnumerateArray())
                {
                    CollectCitationsArray(Field(block, "citations"), list, "原生联网");
                    CollectAnnotationsArray(Field(block, "annotations"), list, "原生联网");
                }
            }
        }
        return list;
    }

    private static void CollectCitationsArray(JsonElement arr, List<WebSearchSource> list, string engine)
    {
        if (arr.ValueKind != JsonValueKind.Array) return;
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                AddSource(list, null, item.GetString(), null, engine);
                continue;
            }
            if (item.ValueKind != JsonValueKind.Object) continue;
            var url = TextOf(Field(item, "url")) ?? TextOf(Field(item, "uri")) ?? TextOf(Field(item, "link"));
            var title = TextOf(Field(item, "title")) ?? TextOf(Field(item, "name"));
            var snippet = TextOf(Field(item, "cited_text")) ?? TextOf(Field(item, "snippet")) ?? TextOf(Field(item, "content"));
            AddSource(list, title, url, snippet, engine);
        }
    }

    private static void CollectAnnotationsArray(JsonElement arr, List<WebSearchSource> list, string engine)
    {
        if (arr.ValueKind != JsonValueKind.Array) return;
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var nested = Field(item, "url_citation");
            var src = nested.ValueKind == JsonValueKind.Object ? nested : item;
            var url = TextOf(Field(src, "url")) ?? TextOf(Field(src, "uri"));
            var title = TextOf(Field(src, "title"));
            var snippet = TextOf(Field(src, "content")) ?? TextOf(Field(src, "cited_text"));
            AddSource(list, title, url, snippet, engine);
        }
    }

    private static void CollectSearchResultsArray(JsonElement arr, List<WebSearchSource> list, string engine)
    {
        if (arr.ValueKind != JsonValueKind.Array) return;
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var url = TextOf(Field(item, "url")) ?? TextOf(Field(item, "link")) ?? TextOf(Field(item, "uri"));
            var title = TextOf(Field(item, "title")) ?? TextOf(Field(item, "site_name"));
            var snippet = TextOf(Field(item, "snippet")) ?? TextOf(Field(item, "summary")) ?? TextOf(Field(item, "content"));
            AddSource(list, title, url, snippet, engine);
        }
    }

    private static void CollectGroundingMetadata(JsonElement meta, List<WebSearchSource> list, string engine)
    {
        if (meta.ValueKind != JsonValueKind.Object) return;
        var chunks = Field(meta, "grounding_chunks");
        if (chunks.ValueKind != JsonValueKind.Array) chunks = Field(meta, "groundingChunks");
        if (chunks.ValueKind != JsonValueKind.Array) return;
        foreach (var chunk in chunks.EnumerateArray())
        {
            var web = Field(chunk, "web");
            if (web.ValueKind != JsonValueKind.Object) continue;
            var url = TextOf(Field(web, "uri")) ?? TextOf(Field(web, "url"));
            var title = TextOf(Field(web, "title"));
            AddSource(list, title, url, null, engine);
        }
    }

    private static void AddSource(List<WebSearchSource> list, string? title, string? url, string? snippet, string engine)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        url = url.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return;
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? uri.Host : title.Trim();
        var cleanSnippet = string.IsNullOrWhiteSpace(snippet) ? null : snippet.Trim();
        if (cleanSnippet is { Length: > 240 }) cleanSnippet = cleanSnippet[..240] + "…";
        list.Add(new WebSearchSource(cleanTitle, url, cleanSnippet, engine));
    }

    private enum NativeKind { Generic, DeepSeek, OpenAI, Gemini, Qwen, Zhipu, OpenRouter, Moonshot, Xai }

    private static NativeKind DetectKind(Provider provider, string endpoint, string modelId)
    {
        if (provider == Provider.DeepSeek) return NativeKind.DeepSeek;
        if (provider == Provider.OpenAI) return NativeKind.OpenAI;
        if (provider == Provider.Gemini) return NativeKind.Gemini;

        string host = Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri) ? uri.Host.ToLowerInvariant() : "";
        string model = modelId.Trim().ToLowerInvariant();

        if (host.Contains("deepseek.com")) return NativeKind.DeepSeek;
        if (host.Contains("openrouter.ai")) return NativeKind.OpenRouter;
        if (host.Contains("aliyuncs.com") || host.Contains("dashscope")) return NativeKind.Qwen;
        if (host.Contains("bigmodel.cn")) return NativeKind.Zhipu;
        if (host.Contains("moonshot.cn") || host.Contains("moonshot.ai")) return NativeKind.Moonshot;
        if (host.Contains("x.ai")) return NativeKind.Xai;
        if (host.Contains("generativelanguage.googleapis.com")) return NativeKind.Gemini;
        if (host.Contains("api.openai.com")) return NativeKind.OpenAI;

        if (model.Contains("deepseek")) return NativeKind.DeepSeek;
        if (model.Contains("qwen")) return NativeKind.Qwen;
        if (model.Contains("glm")) return NativeKind.Zhipu;
        if (model.Contains("gemini")) return NativeKind.Gemini;
        if (model.Contains("kimi") || model.Contains("moonshot")) return NativeKind.Moonshot;
        if (model.Contains("grok")) return NativeKind.Xai;
        if (model.Contains("gpt") || model.StartsWith("o3") || model.StartsWith("o4")) return NativeKind.OpenAI;
        return NativeKind.Generic;
    }

    private static void MergeNested(Dictionary<string, object> body, string[] path, object value)
    {
        for (int i = 0; i < path.Length - 1; i++)
        {
            if (!body.TryGetValue(path[i], out var child) || child is not Dictionary<string, object> dict)
            {
                dict = new Dictionary<string, object>();
                body[path[i]] = dict;
            }
            body = dict;
        }
        body[path[^1]] = value;
    }

    private static JsonElement Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static string? TextOf(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

// Direct client for DeepSeek's official standalone Web Tool REST APIs:
//   - POST https://api.deepseek.com/v1/tools/search (DeepSeek in-house ranked search engine)
//   - POST https://api.deepseek.com/v1/tools/fetch  (DeepSeek official URL-to-Markdown fetcher)
// Uses the same Bearer API key strictly on validated HTTPS DeepSeek endpoints, enabling genuine
// multi-turn ReAct searching and deep reading with full live visibility in the Agent Process Region.
public sealed class DeepSeekWebTools(HttpClient http, string baseUrl, string apiKey)
{
    public static bool CanUse(Provider provider, string endpoint, string apiKey)
    {
        var token = apiKey?.Trim() ?? "";
        if (token.Length == 0 || token.Any(c => c < 33 || c > 126)) return false;
        var addr = provider == Provider.DeepSeek ? Provider.DeepSeek.Address() : (endpoint?.Trim() ?? "");
        if (!Uri.TryCreate(addr, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0)
            return false;
        return provider == Provider.DeepSeek ||
               uri.Host.Equals("api.deepseek.com", StringComparison.OrdinalIgnoreCase) ||
               uri.Host.EndsWith(".deepseek.com", StringComparison.OrdinalIgnoreCase);
    }

    private string NormalizedRoot()
    {
        var root = baseUrl.Trim().TrimEnd('/');
        if (root.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            root = root[..^3];
        return root;
    }

    public async Task<IReadOnlyList<WebSearchSource>?> SearchAsync(string query, int count, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        var endpoint = NormalizedRoot() + "/v1/tools/search";
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0)
            return null;
        var token = apiKey.Trim();
        var payload = new
        {
            type = "text",
            query = query.Trim(),
            count = Math.Clamp(count, 1, 10),
            need_content = false
        };

        for (int attempt = 0; attempt < 2; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(12));
                using var req = new HttpRequestMessage(HttpMethod.Post, uri);
                req.Headers.Authorization = new("Bearer", token);
                req.Content = JsonContent.Create(payload);
                using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
                if ((int)resp.StatusCode == 429 && attempt == 0)
                {
                    await Task.Delay(650, ct);
                    continue;
                }
                if (!resp.IsSuccessStatusCode) return null;
                var json = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                    return [];
                var list = new List<WebSearchSource>();
                foreach (var item in results.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var url = Str(item, "url")?.Trim();
                    if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var parsed) ||
                        (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
                        continue;
                    var title = Str(item, "title")?.Trim();
                    if (string.IsNullOrWhiteSpace(title)) title = Str(item, "site_name")?.Trim() ?? parsed.Host;
                    var summary = Str(item, "summary")?.Trim();
                    var snippet = !string.IsNullOrWhiteSpace(summary) ? summary : Str(item, "snippet")?.Trim();
                    var pubDate = Str(item, "publication_date")?.Trim();
                    if (!string.IsNullOrWhiteSpace(pubDate))
                        snippet = string.IsNullOrWhiteSpace(snippet) ? $"[{pubDate}]" : $"[{pubDate}] {snippet}";
                    if (snippet is { Length: > 320 }) snippet = snippet[..320] + "…";
                    list.Add(new WebSearchSource(title, url, snippet, "DeepSeek 搜索"));
                }
                return list;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { return null; }
        }
        return null;
    }

    public async Task<(string Title, string Content)?> FetchAsync(string url, CancellationToken ct, int maxChars = 4200)
    {
        if (!LocalWebSearch.IsSafePublicHttpUrl(url)) return null;
        var endpoint = NormalizedRoot() + "/v1/tools/fetch";
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0)
            return null;
        var token = apiKey.Trim();

        for (int attempt = 0; attempt < 2; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(14));
                using var req = new HttpRequestMessage(HttpMethod.Post, uri);
                req.Headers.Authorization = new("Bearer", token);
                req.Content = JsonContent.Create(new { url = url.Trim() });
                using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
                if ((int)resp.StatusCode == 429 && attempt == 0)
                {
                    await Task.Delay(650, ct);
                    continue;
                }
                if (!resp.IsSuccessStatusCode) return null;
                var json = await resp.Content.ReadAsStringAsync(timeoutCts.Token);
                using var doc = JsonDocument.Parse(json);
                var content = Str(doc.RootElement, "content")?.Trim();
                if (string.IsNullOrWhiteSpace(content)) return null;
                var title = Str(doc.RootElement, "title")?.Trim() ?? (Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : url);
                if (content.Length > maxChars) content = content[..maxChars] + "…";
                return (title, content);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { return null; }
        }
        return null;
    }

    private static string? Str(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

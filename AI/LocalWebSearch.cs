using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Taiye.AI;

// Zero-API-key local web search client supporting SearXNG (self-hosted JSON API),
// Bing Web Search (China & global friendly), DuckDuckGo HTML, Wikipedia API,
// plus lightweight Readability-style main-content extraction.
public sealed partial class LocalWebSearch(HttpClient http)
{
    private const string BrowserUa =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
    private const int MaxPageBytes = 256 * 1024;
    private const int MaxExcerptChars = 1100;

    public static string BuildQuery(IReadOnlyList<Turn> conversation) => BuildQuery(conversation, DateTime.Now);

    public static string BuildQuery(IReadOnlyList<Turn> conversation, DateTime now)
    {
        var userTurns = conversation
            .Where(t => t.Role.Equals("user", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(t.Text))
            .Select(t => CleanQueryText(t.Text))
            .Where(t => t.Length > 0)
            .ToList();
        if (userTurns.Count == 0) return "";
        var latest = userTurns[^1];
        // Short follow-ups ("那它现在呢？", "原因是什么") benefit from pairing with the prior user topic.
        if (latest.Length <= 14 && userTurns.Count >= 2)
        {
            var prev = userTurns[^2];
            if (prev.Length > 48) prev = prev[..48];
            latest = $"{prev} {latest}";
        }
        // Anchor relative date words ("今天/今日/今年/最新/最近") to the real local date when no explicit 4-digit year is given.
        if (!ExplicitYearRegex().IsMatch(latest))
        {
            if (TodayRelativeRegex().IsMatch(latest))
                latest = $"{now:yyyy年M月d日} {latest}";
            else if (RecentRelativeRegex().IsMatch(latest))
                latest = $"{now:yyyy年} {latest}";
        }
        return latest.Length > 120 ? latest[..120].Trim() : latest;
    }

    // Heuristic used when web search is in autonomous (non-forced) mode and running via local free search:
    // triggers local retrieval only for queries likely needing live, recent, or external factual lookup.
    public static bool NeedsWebSearch(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return false;
        return AutonomousSearchTriggerRegex().IsMatch(query);
    }

    public async Task<WebSearchResult> SearchAsync(string query, WebSearchOptions options, CancellationToken ct)
    {
        var cleaned = CleanQueryText(query);
        if (cleaned.Length == 0)
            return new WebSearchResult("", [], "", "未检索");

        int maxResults = Math.Clamp(options.MaxResults, 1, 8);
        var collected = new List<WebSearchSource>();
        var usedEngines = new List<string>();

        async Task TryRun(string label, Func<CancellationToken, Task<IReadOnlyList<WebSearchSource>>> runner)
        {
            try
            {
                using var perEngineCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                perEngineCts.CancelAfter(TimeSpan.FromSeconds(8));
                var items = await runner(perEngineCts.Token);
                if (items.Count > 0)
                {
                    int added = 0;
                    foreach (var item in items)
                    {
                        if (collected.Any(existing => existing.Url.Equals(item.Url, StringComparison.OrdinalIgnoreCase)))
                            continue;
                        collected.Add(item);
                        added++;
                        if (collected.Count >= maxResults) break;
                    }
                    if (added > 0 && !usedEngines.Contains(label))
                        usedEngines.Add(label);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { /* Gracefully continue to fallback engines. */ }
        }

        switch (options.LocalEngine)
        {
            case LocalSearchEngine.Searxng:
                if (!string.IsNullOrWhiteSpace(options.SearxngUrl))
                    await TryRun("SearXNG", token => SearchSearxngAsync(options.SearxngUrl!, cleaned, maxResults, token));
                break;

            case LocalSearchEngine.Bing:
                await TryRun("Bing", token => SearchBingAsync(cleaned, maxResults, token));
                break;

            case LocalSearchEngine.DuckDuckGo:
                await TryRun("DuckDuckGo", token => SearchDuckDuckGoAsync(cleaned, maxResults, token));
                break;

            default: // Auto: SearXNG (if configured) -> Bing -> DuckDuckGo -> Wikipedia
                if (!string.IsNullOrWhiteSpace(options.SearxngUrl))
                    await TryRun("SearXNG", token => SearchSearxngAsync(options.SearxngUrl!, cleaned, maxResults, token));
                if (collected.Count < 3)
                    await TryRun("Bing", token => SearchBingAsync(cleaned, maxResults, token));
                if (collected.Count < 3)
                    await TryRun("DuckDuckGo", token => SearchDuckDuckGoAsync(cleaned, maxResults, token));
                if (collected.Count < 2)
                    await TryRun("Wikipedia", token => SearchWikipediaAsync(cleaned, Math.Min(3, maxResults), token));
                break;
        }

        var finalSources = collected.Take(maxResults).ToList();
        var excerpts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (options.FetchPages && finalSources.Count > 0)
        {
            var top = finalSources.Take(Math.Min(3, finalSources.Count)).ToList();
            var tasks = top.Select(async src =>
            {
                var excerpt = await FetchPageExcerptAsync(src.Url, ct);
                return (src.Url, excerpt);
            });
            foreach (var (url, excerpt) in await Task.WhenAll(tasks))
            {
                if (!string.IsNullOrWhiteSpace(excerpt))
                    excerpts[url] = excerpt;
            }
        }

        var summary = usedEngines.Count == 0 ? "本地免费搜索" : string.Join(" + ", usedEngines);
        var contextPrompt = FormatContextPrompt(cleaned, finalSources, excerpts);
        return new WebSearchResult(cleaned, finalSources, contextPrompt, summary);
    }

    public async Task<IReadOnlyList<WebSearchSource>> SearchSearxngAsync(string baseUrl, string query, int maxResults, CancellationToken ct)
    {
        if (!TryValidateSearxngBase(baseUrl, out var root))
            throw new ArgumentException("SearXNG 地址无效，请填写 http:// 或 https:// 地址。");
        var uri = new Uri(root.TrimEnd('/') + "/search?format=json&q=" + Uri.EscapeDataString(query));
        using var req = CreateRequest(uri, acceptJson: true);
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode) return [];
        var json = await ReadLimitedStringAsync(resp.Content, MaxPageBytes, ct);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
            return [];
        var list = new List<WebSearchSource>();
        foreach (var item in results.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var url = item.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString()?.Trim() : null;
            var title = item.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()?.Trim() : null;
            var snippet = item.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()?.Trim() : null;
            if (!IsValidHttpUrl(url)) continue;
            list.Add(new WebSearchSource(
                string.IsNullOrWhiteSpace(title) ? new Uri(url!).Host : CollapseWhitespace(title),
                url!,
                TrimSnippet(snippet),
                "SearXNG"));
            if (list.Count >= maxResults) break;
        }
        return list;
    }

    public async Task<IReadOnlyList<WebSearchSource>> SearchBingAsync(string query, int maxResults, CancellationToken ct)
    {
        var uri = new Uri($"https://cn.bing.com/search?q={Uri.EscapeDataString(query)}&count={Math.Clamp(maxResults + 3, 5, 12)}&setlang=zh-hans");
        using var resp = await SendFollowingSafeRedirectsAsync(uri, acceptJson: false, acceptZh: true, ct);
        if (resp is null || !resp.IsSuccessStatusCode) return [];
        var html = await ReadLimitedStringAsync(resp.Content, MaxPageBytes, ct);
        return ParseBingHtml(html, maxResults);
    }

    public async Task<IReadOnlyList<WebSearchSource>> SearchDuckDuckGoAsync(string query, int maxResults, CancellationToken ct)
    {
        var uri = new Uri($"https://html.duckduckgo.com/html/?q={Uri.EscapeDataString(query)}");
        using var resp = await SendFollowingSafeRedirectsAsync(uri, acceptJson: false, acceptZh: true, ct);
        if (resp is null || !resp.IsSuccessStatusCode) return [];
        var html = await ReadLimitedStringAsync(resp.Content, MaxPageBytes, ct);
        return ParseDuckDuckGoHtml(html, maxResults);
    }

    public async Task<IReadOnlyList<WebSearchSource>> SearchWikipediaAsync(string query, int maxResults, CancellationToken ct)
    {
        bool hasCjk = query.Any(c => c is >= '\u4E00' and <= '\u9FFF');
        string host = hasCjk ? "zh.wikipedia.org" : "en.wikipedia.org";
        var uri = new Uri($"https://{host}/w/api.php?action=query&list=search&srsearch={Uri.EscapeDataString(query)}&srlimit={Math.Clamp(maxResults, 1, 5)}&utf8=1&format=json");
        using var resp = await SendFollowingSafeRedirectsAsync(uri, acceptJson: true, acceptZh: false, ct);
        if (resp is null || !resp.IsSuccessStatusCode) return [];
        var json = await ReadLimitedStringAsync(resp.Content, MaxPageBytes, ct);
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("query", out var qObj) ||
            !qObj.TryGetProperty("search", out var arr) ||
            arr.ValueKind != JsonValueKind.Array)
            return [];
        var list = new List<WebSearchSource>();
        foreach (var item in arr.EnumerateArray())
        {
            var title = item.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            if (string.IsNullOrWhiteSpace(title)) continue;
            var snippet = item.TryGetProperty("snippet", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            var url = $"https://{host}/wiki/{Uri.EscapeDataString(title.Replace(' ', '_'))}";
            list.Add(new WebSearchSource(title.Trim(), url, TrimSnippet(StripHtml(snippet ?? "")), "Wikipedia"));
            if (list.Count >= maxResults) break;
        }
        return list;
    }

    public static IReadOnlyList<WebSearchSource> ParseBingHtml(string html, int maxResults)
    {
        var list = new List<WebSearchSource>();
        if (string.IsNullOrWhiteSpace(html)) return list;
        foreach (Match block in BingAlgoRegex().Matches(html))
        {
            var chunk = block.Value;
            var linkMatch = BingHeadingLinkRegex().Match(chunk);
            if (!linkMatch.Success) continue;
            var rawHref = WebUtility.HtmlDecode(linkMatch.Groups["href"].Value).Trim();
            var url = ResolveBingUrl(rawHref);
            if (!IsValidHttpUrl(url)) continue;
            var title = CollapseWhitespace(StripHtml(linkMatch.Groups["title"].Value));
            if (title.Length == 0) continue;
            var snippetMatch = BingSnippetRegex().Match(chunk);
            var snippet = snippetMatch.Success ? TrimSnippet(StripHtml(snippetMatch.Groups["body"].Value)) : null;
            list.Add(new WebSearchSource(title, url!, snippet, "Bing"));
            if (list.Count >= maxResults) break;
        }
        return list;
    }

    public static IReadOnlyList<WebSearchSource> ParseDuckDuckGoHtml(string html, int maxResults)
    {
        var list = new List<WebSearchSource>();
        if (string.IsNullOrWhiteSpace(html)) return list;
        var links = DdgLinkRegex().Matches(html);
        var snippets = DdgSnippetRegex().Matches(html);
        for (int i = 0; i < links.Count && list.Count < maxResults; i++)
        {
            var rawHref = WebUtility.HtmlDecode(links[i].Groups["href"].Value).Trim();
            var url = ResolveDuckDuckGoUrl(rawHref);
            if (!IsValidHttpUrl(url)) continue;
            var title = CollapseWhitespace(StripHtml(links[i].Groups["title"].Value));
            if (title.Length == 0) continue;
            string? snippet = i < snippets.Count ? TrimSnippet(StripHtml(snippets[i].Groups["body"].Value)) : null;
            list.Add(new WebSearchSource(title, url!, snippet, "DuckDuckGo"));
        }
        return list;
    }

    public async Task<string?> FetchPageExcerptAsync(string url, CancellationToken ct, int maxChars = MaxExcerptChars)
    {
        if (!IsSafePublicHttpUrl(url)) return null;
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(6));
            using var resp = await SendFollowingSafeRedirectsAsync(new Uri(url), acceptJson: false, acceptZh: true, timeoutCts.Token);
            if (resp is null || !resp.IsSuccessStatusCode) return null;
            var mediaType = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (mediaType.Length > 0 &&
                !mediaType.Contains("html", StringComparison.OrdinalIgnoreCase) &&
                !mediaType.Contains("text/plain", StringComparison.OrdinalIgnoreCase) &&
                !mediaType.Contains("xml", StringComparison.OrdinalIgnoreCase))
                return null;
            var content = await ReadLimitedStringAsync(resp.Content, MaxPageBytes, timeoutCts.Token);
            return ExtractReadableText(content, maxChars, url);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return null; }
    }

    public static string ExtractReadableText(string html, int maxChars = MaxExcerptChars, string? sourceUrl = null)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";
        // First try Mozilla Readability via SmartReader (Apache-2.0) for high-precision article extraction.
        try
        {
            var article = SmartReader.Reader.ParseArticle(sourceUrl ?? "https://example.org/", html);
            var textContent = article?.IsReadable == true ? article.TextContent : null;
            if (!string.IsNullOrWhiteSpace(textContent))
            {
                var cleanArticle = CollapseWhitespace(textContent);
                if (cleanArticle.Length >= 120)
                    return cleanArticle.Length > maxChars ? cleanArticle[..maxChars] + "…" : cleanArticle;
            }
        }
        catch { /* Fall back to lightweight structural extractor below. */ }

        // Remove non-content elements first.
        var cleaned = NonContentBlockRegex().Replace(html, " ");
        // Prefer <article> or <main> if it carries meaningful content.
        var focus = MainContentRegex().Match(cleaned);
        if (focus.Success)
        {
            var focusedText = CollapseWhitespace(StripHtml(focus.Groups["body"].Value));
            if (focusedText.Length >= 160)
                return focusedText.Length > maxChars ? focusedText[..maxChars] + "…" : focusedText;
        }
        var text = CollapseWhitespace(StripHtml(cleaned));
        return text.Length > maxChars ? text[..maxChars] + "…" : text;
    }

    public static string FormatContextPrompt(
        string query,
        IReadOnlyList<WebSearchSource> sources,
        IReadOnlyDictionary<string, string>? excerpts = null)
    {
        if (sources.Count == 0) return "";
        var sb = new StringBuilder();
        sb.AppendLine($"【联网检索参考资料】当前日期：{DateTime.Now:yyyy-MM-dd}；检索词：{query}");
        sb.AppendLine("以下是实时检索到的网页结果，请结合这些资料回答用户问题；引用具体事实或数据时请用 [1]、[2] 标注对应来源编号；若检索资料未覆盖某些细节请如实说明，切勿编造链接或事实。");
        sb.AppendLine();
        for (int i = 0; i < sources.Count; i++)
        {
            var src = sources[i];
            sb.AppendLine($"[{i + 1}] {src.Title}");
            sb.AppendLine($"URL: {src.Url}");
            if (!string.IsNullOrWhiteSpace(src.Snippet))
                sb.AppendLine($"摘要: {src.Snippet}");
            if (excerpts != null && excerpts.TryGetValue(src.Url, out var excerpt) && !string.IsNullOrWhiteSpace(excerpt))
                sb.AppendLine($"正文摘录: {excerpt}");
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    public static bool TryValidateSearxngBase(string? url, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(url)) return false;
        var trimmed = url.Trim().TrimEnd('/');
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            return false;
        normalized = trimmed;
        return true;
    }

    internal static string? ResolveBingUrl(string href)
    {
        if (string.IsNullOrWhiteSpace(href)) return null;
        if (href.StartsWith("//", StringComparison.Ordinal)) href = "https:" + href;
        if (!Uri.TryCreate(href, UriKind.Absolute, out var uri)) return null;
        if (uri.Host.EndsWith("bing.com", StringComparison.OrdinalIgnoreCase) &&
            uri.AbsolutePath.StartsWith("/ck/a", StringComparison.OrdinalIgnoreCase))
        {
            var uParam = ExtractQueryParam(uri.Query, "u");
            if (!string.IsNullOrEmpty(uParam) && uParam.StartsWith("a1", StringComparison.Ordinal))
            {
                var decoded = TryDecodeBase64Url(uParam[2..]);
                if (IsValidHttpUrl(decoded)) return decoded;
            }
        }
        return IsValidHttpUrl(href) ? href : null;
    }

    internal static string? ResolveDuckDuckGoUrl(string href)
    {
        if (string.IsNullOrWhiteSpace(href)) return null;
        if (href.StartsWith("//", StringComparison.Ordinal)) href = "https:" + href;
        if (!Uri.TryCreate(href, UriKind.Absolute, out var uri)) return null;
        if (uri.Host.Contains("duckduckgo.com", StringComparison.OrdinalIgnoreCase))
        {
            var uddg = ExtractQueryParam(uri.Query, "uddg");
            if (IsValidHttpUrl(uddg)) return uddg;
        }
        return IsValidHttpUrl(href) ? href : null;
    }

    private static string? ExtractQueryParam(string query, string key)
    {
        var trimmed = query.TrimStart('?');
        foreach (var pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            if (parts.Length == 2 && parts[0].Equals(key, StringComparison.OrdinalIgnoreCase))
                return Uri.UnescapeDataString(parts[1].Replace('+', ' '));
        }
        return null;
    }

    private static string? TryDecodeBase64Url(string input)
    {
        try
        {
            var s = input.Replace('-', '+').Replace('_', '/');
            int mod = s.Length % 4;
            if (mod == 2) s += "==";
            else if (mod == 3) s += "=";
            else if (mod == 1) return null;
            return Encoding.UTF8.GetString(Convert.FromBase64String(s));
        }
        catch { return null; }
    }

    private static bool IsValidHttpUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    public static bool IsSafePublicHttpUrl(string? url)
    {
        if (!IsValidHttpUrl(url)) return false;
        var uri = new Uri(url!);
        var host = uri.Host;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
            return false;
        if (IPAddress.TryParse(host, out var ip))
            return !IsPrivateOrLoopback(ip);
        return true;
    }

    private static bool IsPrivateOrLoopback(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            return b[0] == 10 ||
                   (b[0] == 172 && b[1] is >= 16 and <= 31) ||
                   (b[0] == 192 && b[1] == 168) ||
                   (b[0] == 169 && b[1] == 254) ||
                   b[0] == 0;
        }
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6UniqueLocal;
        return false;
    }

    // App HttpClient disables auto-redirect to protect API keys; web search & public page fetches
    // carry no credentials and safely follow up to 3 public HTTP(S) redirects (e.g., cn.bing.com -> www.bing.com).
    private async Task<HttpResponseMessage?> SendFollowingSafeRedirectsAsync(Uri startUri, bool acceptJson, bool acceptZh, CancellationToken ct)
    {
        var current = startUri;
        for (int hop = 0; hop <= 3; hop++)
        {
            using var req = CreateRequest(current, acceptJson);
            if (acceptZh) req.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8");
            var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            int code = (int)resp.StatusCode;
            if (code is 301 or 302 or 303 or 307 or 308 && resp.Headers.Location is { } loc)
            {
                var next = loc.IsAbsoluteUri ? loc : new Uri(current, loc);
                resp.Dispose();
                if (!IsSafePublicHttpUrl(next.AbsoluteUri)) return null;
                current = next;
                continue;
            }
            return resp;
        }
        return null;
    }

    private static HttpRequestMessage CreateRequest(Uri uri, bool acceptJson)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, uri);
        req.Headers.TryAddWithoutValidation("User-Agent", BrowserUa);
        req.Headers.TryAddWithoutValidation("Accept", acceptJson ? "application/json" : "text/html,application/xhtml+xml");
        return req;
    }

    private static async Task<string> ReadLimitedStringAsync(HttpContent content, int maxBytes, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buffer = new byte[8192];
        int remaining = maxBytes;
        while (remaining > 0)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), ct);
            if (read <= 0) break;
            ms.Write(buffer, 0, read);
            remaining -= read;
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static string CleanQueryText(string text)
    {
        var s = CollapseWhitespace(text);
        s = LeadingFillerRegex().Replace(s, "").Trim();
        return s;
    }

    private static string StripHtml(string html) =>
        WebUtility.HtmlDecode(HtmlTagRegex().Replace(html, " "));

    private static string CollapseWhitespace(string text) =>
        MultiSpaceRegex().Replace(text, " ").Trim();

    private static string? TrimSnippet(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var clean = CollapseWhitespace(text);
        return clean.Length > 260 ? clean[..260] + "…" : clean;
    }

    [GeneratedRegex(@"<li\b[^>]*class=""[^""]*\bb_algo\b[^""]*""[^>]*>[\s\S]*?</li>", RegexOptions.IgnoreCase)]
    private static partial Regex BingAlgoRegex();

    [GeneratedRegex(@"<h2[^>]*>\s*<a\b[^>]*href=""(?<href>[^""]+)""[^>]*>(?<title>[\s\S]*?)</a>", RegexOptions.IgnoreCase)]
    private static partial Regex BingHeadingLinkRegex();

    [GeneratedRegex(@"<div[^>]*class=""[^""]*\bb_caption\b[^""]*""[^>]*>[\s\S]*?<p[^>]*>(?<body>[\s\S]*?)</p>", RegexOptions.IgnoreCase)]
    private static partial Regex BingSnippetRegex();

    [GeneratedRegex(@"<a\b[^>]*class=""[^""]*\bresult__a\b[^""]*""[^>]*href=""(?<href>[^""]+)""[^>]*>(?<title>[\s\S]*?)</a>", RegexOptions.IgnoreCase)]
    private static partial Regex DdgLinkRegex();

    [GeneratedRegex(@"<(?:a|div)\b[^>]*class=""[^""]*\bresult__snippet\b[^""]*""[^>]*>(?<body>[\s\S]*?)</(?:a|div)>", RegexOptions.IgnoreCase)]
    private static partial Regex DdgSnippetRegex();

    [GeneratedRegex(@"<(script|style|noscript|svg|nav|header|footer|aside|form)\b[^>]*>[\s\S]*?</\1>|<!--[\s\S]*?-->", RegexOptions.IgnoreCase)]
    private static partial Regex NonContentBlockRegex();

    [GeneratedRegex(@"<(article|main)\b[^>]*>(?<body>[\s\S]*?)</\1>", RegexOptions.IgnoreCase)]
    private static partial Regex MainContentRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"^(?:请帮我|帮我|请问|请你|能不能|麻烦|查一下|搜一下|搜索一下|联网搜一下|联网查一下|联网搜索|[：:，,\s])+")]
    private static partial Regex LeadingFillerRegex();

    [GeneratedRegex(@"(最新|今天|今日|昨天|明天|今年|去年|近期|最近|目前|现在|实时|新闻|热搜|天气|股价|汇率|价格|多少钱|官网|发布|上线|版本|政策|分数线|高考|考研|比赛|比分|排名|获奖|诺贝尔|查一下|搜一下|联网|202[4-9]|203\d|\blatest\b|\btoday\b|\bcurrent\b|\bnews\b|\bweather\b|\bprice\b|\brelease\b|\bsearch\b)", RegexOptions.IgnoreCase)]
    private static partial Regex AutonomousSearchTriggerRegex();

    [GeneratedRegex(@"\b20\d{2}\b")]
    private static partial Regex ExplicitYearRegex();

    [GeneratedRegex(@"(今天|今日|本日|\btoday\b)", RegexOptions.IgnoreCase)]
    private static partial Regex TodayRelativeRegex();

    [GeneratedRegex(@"(今年|近期|最近|最新|目前|现在|\bthis year\b|\blatest\b|\brecent\b)", RegexOptions.IgnoreCase)]
    private static partial Regex RecentRelativeRegex();
}

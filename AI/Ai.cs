using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Taiye.AI;

public record Turn(string Role, string Text, string? Image = null);

public sealed class Solver(HttpClient http, string endpoint, string key)
{
    private async Task<HttpResponseMessage> SendAsync(string path, object? body, CancellationToken ct, bool hasEffort = false)
    {
        ct.ThrowIfCancellationRequested();
        if (!Uri.TryCreate(endpoint.Trim().TrimEnd('/') + path, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new ArgumentException("请填写有效的 HTTPS API 地址。");
        var token = key.Trim();
        if (token.Length == 0 || token.Any(c => c < 33 || c > 126))
            throw new ArgumentException("请检查 API 密钥。");

        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, uri);
        request.Headers.Authorization = new("Bearer", token);
        if (body is not null) request.Content = JsonContent.Create(body);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new HttpRequestException("连接 AI 服务失败，请检查网络或地址。", null, ex.StatusCode);
        }
        if (response.IsSuccessStatusCode) return response;

        // Providers may echo credentials in both the error body and reason phrase.
        using var failed = response;
        var status = response.StatusCode;
        if (hasEffort && (int)status is 400 or 422)
        {
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
            var buffer = new char[8192];
            var count = await reader.ReadBlockAsync(buffer.AsMemory(), ct);
            if (MentionsEffort(new string(buffer, 0, count))) throw EffortRejected(status);
        }
        throw new HttpRequestException($"AI 服务请求失败（HTTP {(int)status}）。", null, status);
    }

    private static bool MentionsEffort(string error) =>
        error.Contains("effort", StringComparison.OrdinalIgnoreCase) || error.Contains("思考强度");

    private static HttpRequestException EffortRejected(System.Net.HttpStatusCode? status = null) =>
        new("服务拒绝了思考强度参数，请检查当前模型支持的档位。", null, status);

    public async Task<string[]> ModelsAsync(CancellationToken ct)
    {
        using var response = await SendAsync("/models", null, ct);
        var root = Parse(await response.Content.ReadAsStringAsync(ct));
        if (Field(root, "data").ValueKind != JsonValueKind.Array) throw InvalidReply();
        return root.GetProperty("data").EnumerateArray()
            .Select(item => Field(item, "id"))
            .Where(id => id.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(id.GetString()))
            .Select(id => id.GetString()!).Distinct().ToArray();
    }

    private static object Content(Turn turn) => turn.Image is null ? turn.Text : new object[]
    {
        new { type = "text", text = turn.Text },
        new { type = "image_url", image_url = new { url = turn.Image } }
    };

    public async IAsyncEnumerable<string> SolveAsync(string model, IReadOnlyList<Turn> messages,
        [EnumeratorCancellation] CancellationToken ct, string? effort = null)
    {
        if (effort is not (null or "low" or "medium" or "high" or "xhigh"))
            throw new ArgumentException("请选择有效的思考强度。", nameof(effort));
        var body = new Dictionary<string, object>
        {
            ["model"] = model,
            ["messages"] = messages.Select(t => new { role = t.Role, content = Content(t) }),
            ["stream"] = true
        };
        if (effort is not null) body["reasoning_effort"] = effort;
        using var response = await SendAsync("/chat/completions", body, ct, effort is not null);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        bool answered = false, completed = false;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith(':')) continue;
            if (line.TrimStart().StartsWith('{'))
            {
                // Some compatible gateways ignore stream=true and return a single JSON document.
                var json = line + "\n" + await reader.ReadToEndAsync(ct);
                var answer = Answer(Parse(json), "message");
                if (string.IsNullOrWhiteSpace(answer)) throw InvalidReply();
                yield return answer;
                yield break;
            }
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var data = line[5..].Trim();
            if (data == "[DONE]") { completed = true; break; }
            if (data.Length == 0) continue;
            var root = Parse(data);
            var choices = Field(root, "choices");
            if (choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0 &&
                Field(choices[0], "finish_reason").ValueKind == JsonValueKind.String) completed = true;
            if (Answer(root, "delta") is { Length: > 0 } chunk)
            {
                answered = true;
                yield return chunk;
            }
        }
        if (!answered || !completed) throw InvalidReply();
    }

    private static string? Answer(JsonElement root, string kind)
    {
        var error = Field(root, "error");
        if (error.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null) && MentionsEffort(error.ToString()))
            throw EffortRejected();
        var choices = Field(root, "choices");
        if (choices.ValueKind != JsonValueKind.Array) throw InvalidReply();
        if (choices.GetArrayLength() == 0) return null;
        var text = Field(Field(choices[0], kind), "content");
        return text.ValueKind == JsonValueKind.String ? text.GetString() : null;
    }

    private static JsonElement Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    private static JsonElement Parse(string data)
    {
        try { return JsonSerializer.Deserialize<JsonElement>(data); }
        catch (JsonException) { throw InvalidReply(); }
    }

    private static InvalidDataException InvalidReply() => new("AI 服务未返回有效结果，请检查模型或重试。");
}

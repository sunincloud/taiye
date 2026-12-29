using System.Text;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Taiye.AI;

public sealed record McpServerConfig(
    string Name,
    string Transport = "stdio",
    string Command = "",
    string Arguments = "",
    string Endpoint = "",
    bool Enabled = true);

// MCP (Model Context Protocol) client manager powered by the official ModelContextProtocol C# SDK (MIT).
public sealed class McpHost(HttpClient http) : IAsyncDisposable
{
    private readonly List<(string ServerName, McpClient Client, IList<McpClientTool> Tools)> connected = [];
    private readonly SemaphoreSlim gate = new(1, 1);
    private string configFingerprint = "";

    public sealed record ServerStatus(string Name, bool Connected, int ToolCount, string[] ToolNames, string? Error = null);

    public async Task<IReadOnlyList<AgentTool>> EnsureConnectedToolsAsync(IReadOnlyList<McpServerConfig> configs, CancellationToken ct)
    {
        var enabled = configs.Where(c => c.Enabled && !string.IsNullOrWhiteSpace(c.Name)).ToList();
        var fingerprint = JsonSerializer.Serialize(enabled);
        await gate.WaitAsync(ct);
        try
        {
            if (fingerprint != configFingerprint)
            {
                await DisconnectAllUnsafeAsync();
                configFingerprint = fingerprint;
                foreach (var cfg in enabled)
                {
                    try
                    {
                        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        cts.CancelAfter(TimeSpan.FromSeconds(12));
                        var client = await ConnectSingleAsync(cfg, cts.Token);
                        var tools = await client.ListToolsAsync(cancellationToken: cts.Token);
                        connected.Add((SanitizeId(cfg.Name), client, tools));
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch { /* Skip unreachable MCP servers so chat stays responsive. */ }
                }
            }

            var result = new List<AgentTool>();
            foreach (var (serverName, client, tools) in connected)
            {
                foreach (var tool in tools)
                {
                    var capturedClient = client;
                    var capturedTool = tool;
                    var wireName = $"mcp_{serverName}_{SanitizeId(tool.Name)}";
                    if (wireName.Length > 60) wireName = wireName[..60];
                    var schema = tool.JsonSchema.ValueKind == JsonValueKind.Object
                        ? tool.JsonSchema
                        : JsonDocument.Parse("""{"type":"object","properties":{}}""").RootElement;
                    result.Add(new AgentTool(
                        Name: wireName,
                        DisplayLabel: $"MCP · {serverName}/{tool.Name}",
                        Description: string.IsNullOrWhiteSpace(tool.Description) ? $"MCP tool {tool.Name} on {serverName}" : tool.Description,
                        ParametersSchema: schema,
                        ExecuteAsync: async (argsJson, token) =>
                        {
                            var args = ParseArguments(argsJson);
                            var callRes = await capturedClient.CallToolAsync(capturedTool.Name, args, cancellationToken: token);
                            return ExtractToolOutput(callRes);
                        },
                        RequiresApproval: true));
                }
            }
            return result;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<ServerStatus> TestServerAsync(McpServerConfig cfg, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(12));
            await using var client = await ConnectSingleAsync(cfg, cts.Token);
            var tools = await client.ListToolsAsync(cancellationToken: cts.Token);
            return new(cfg.Name, true, tools.Count, tools.Select(t => t.Name).ToArray());
        }
        catch (Exception ex)
        {
            return new(cfg.Name, false, 0, [], ex.Message);
        }
    }

    private async Task<McpClient> ConnectSingleAsync(McpServerConfig cfg, CancellationToken ct)
    {
        IClientTransport transport;
        if (cfg.Transport.Equals("http", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(cfg.Endpoint.Trim(), UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                throw new ArgumentException("MCP HTTP 地址无效，请填写 http:// 或 https:// 地址。");
            transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Name = cfg.Name,
                Endpoint = uri
            }, http, ownsHttpClient: false);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(cfg.Command))
                throw new ArgumentException("请填写 MCP 启动命令（例如 npx、uvx 或可执行文件路径）。");
            transport = new StdioClientTransport(new StdioClientTransportOptions
            {
                Name = cfg.Name,
                Command = cfg.Command.Trim(),
                Arguments = SplitArgs(cfg.Arguments)
            });
        }
        return await McpClient.CreateAsync(transport, cancellationToken: ct);
    }

    private static IReadOnlyDictionary<string, object?> ParseArguments(string json)
    {
        var dict = new Dictionary<string, object?>();
        if (string.IsNullOrWhiteSpace(json)) return dict;
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return dict;
        foreach (var prop in doc.RootElement.EnumerateObject())
            dict[prop.Name] = ConvertValue(prop.Value);
        return dict;
    }

    private static object? ConvertValue(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.String => el.GetString(),
        JsonValueKind.Number => el.TryGetInt64(out var l) ? l : el.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => JsonSerializer.Deserialize<object>(el.GetRawText())
    };

    private static string ExtractToolOutput(CallToolResult result)
    {
        var sb = new StringBuilder();
        if (result.Content != null)
        {
            foreach (var block in result.Content)
            {
                if (block is TextContentBlock txt && !string.IsNullOrWhiteSpace(txt.Text))
                {
                    if (sb.Length > 0) sb.AppendLine();
                    sb.Append(txt.Text);
                }
            }
        }
        if (sb.Length == 0 && result.StructuredContent is not null)
            sb.Append(result.StructuredContent.ToString());
        var text = sb.Length == 0 ? (result.IsError == true ? "MCP 工具调用返回错误" : "执行完成") : sb.ToString();
        return text.Length > 6000 ? text[..6000] + "\n…（MCP 输出已截断）" : text;
    }

    private static string[] SplitArgs(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        var args = new List<string>();
        var current = new StringBuilder();
        bool inQuotes = false;
        foreach (char c in raw)
        {
            if (c == '"') { inQuotes = !inQuotes; continue; }
            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (current.Length > 0) { args.Add(current.ToString()); current.Clear(); }
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) args.Add(current.ToString());
        return args.ToArray();
    }

    private static string SanitizeId(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (char c in value)
            sb.Append(char.IsLetterOrDigit(c) || c == '_' ? char.ToLowerInvariant(c) : '_');
        var s = sb.ToString().Trim('_');
        return s.Length == 0 ? "srv" : s;
    }

    private async Task DisconnectAllUnsafeAsync()
    {
        foreach (var (_, client, _) in connected)
        {
            try { await client.DisposeAsync(); } catch { }
        }
        connected.Clear();
    }

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync();
        try { await DisconnectAllUnsafeAsync(); }
        finally { gate.Release(); gate.Dispose(); }
    }
}

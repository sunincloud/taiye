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

var prompts = Enumerable.Range(0, 3).Select(TutorPrompt.Build).ToArray();
Check(prompts[0].Contains("分步") && prompts[1].Contains("不透露最终答案") &&
    prompts[2].Contains("直接") && prompts.Distinct().Count() == 3, "teaching modes");
foreach (var prompt in prompts)
    foreach (var rule in new[] { "数学", "语文", "英语", "物理", "化学", "看不清", "追问", "Markdown", "$$" })
        Check(prompt.Contains(rule), $"missing tutor instruction: {rule}");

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
Console.WriteLine("AI tests passed");

sealed class Fake : HttpMessageHandler
{
    public HttpStatusCode Status = HttpStatusCode.OK;
    public Func<HttpRequestMessage, HttpContent> Reply = null!;
    public string? Path, Auth;
    public string Body = "";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Path = request.RequestUri!.AbsolutePath;
        Auth = request.Headers.Authorization?.ToString();
        Body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        return new HttpResponseMessage(Status) { Content = Reply(request) };
    }
}

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Taiye.Storage;

public record SearchSource(
    string Title,
    string Url,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Snippet = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Engine = null);

public record AttachedDoc(
    string Name,
    string Kind,
    string ExtractedText);

public record AgentStepRecord(
    string Tool,
    string Label,
    string Summary,
    bool Succeeded = true,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Input = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail = null,
    int ElapsedMs = 0);

public record TraceNode(
    string Kind,
    string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Tool = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Label = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Input = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Detail = null,
    bool Succeeded = true,
    int ElapsedMs = 0,
    int BatchId = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RawInput = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ApprovalStatus = null);

public record Entry(
    string Role,
    string Text,
    string? Image = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reasoning = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<SearchSource>? Sources = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<string>? Images = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<AttachedDoc>? Documents = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<AgentStepRecord>? AgentSteps = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UsageSummary = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<TraceNode>? Trace = null)
{
    public List<string> AllImages()
    {
        var list = new List<string>();
        if (!string.IsNullOrEmpty(Image)) list.Add(Image);
        if (Images != null)
            foreach (var img in Images)
                if (!string.IsNullOrEmpty(img) && !list.Contains(img)) list.Add(img);
        return list;
    }
}

public sealed class Chat
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Title { get; set; } = string.Empty;
    public bool Pinned { get; set; }
    public DateTime Updated { get; set; } = DateTime.Now;
    public List<Entry> Messages { get; set; } = [];
}

public sealed class History(string folder)
{
    private readonly string path = Path.Combine(Path.GetFullPath(folder), "history.json");
    private const string BackupPrefix = "history.json.corrupt.";
    private (long Length, DateTime Modified)? knownGood;
    private static readonly JsonSerializerOptions Options = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    public List<Chat> Load() => Read().Chats;

    private (List<Chat> Chats, bool Damaged) Read()
    {
        knownGood = null;
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var stamp = (stream.Length, File.GetLastWriteTimeUtc(stream.SafeFileHandle));
            var chats = JsonSerializer.Deserialize<List<Chat>>(stream, Options);
            if (chats is null) return ([], true);
            // Nullable annotations do not enforce collection element types.
            int removed = chats.RemoveAll(chat => chat is null || string.IsNullOrWhiteSpace(chat.Id) ||
                                                 chat.Messages.Exists(message => message is null));
            if (removed == 0) knownGood = stamp;
            return (chats, removed != 0);
        }
        catch (JsonException)
        {
            return ([], true);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return ([], false);
        }
    }

    public void Save(List<Chat> chats)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, chats, Options);
                stream.Flush(flushToDisk: true);
            }
            // Recheck only files that changed since we last loaded or saved them.
            var existing = new FileInfo(path);
            if (existing.Exists && knownGood != (existing.Length, existing.LastWriteTimeUtc) && Read().Damaged)
                File.Copy(path, Path.Combine(existing.DirectoryName!, $"{BackupPrefix}{Guid.NewGuid():N}.bak"));

            var snapshot = new FileInfo(temp);
            var stamp = (snapshot.Length, snapshot.LastWriteTimeUtc);
            try
            {
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception ex) when (OperatingSystem.IsWindows() && ex is UnauthorizedAccessException or IOException)
            {
                if (!WindowsRename.TryReplace(temp, path)) throw;
            }
            knownGood = stamp;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public void Clear()
    {
        try
        {
            File.Delete(path);
            knownGood = null;
            foreach (var backup in Directory.EnumerateFiles(Path.GetDirectoryName(path)!, $"{BackupPrefix}*.bak"))
            {
                var name = Path.GetFileNameWithoutExtension(backup);
                if (Guid.TryParseExact(name[BackupPrefix.Length..], "N", out _))
                    File.Delete(backup);
            }
        }
        catch (DirectoryNotFoundException)
        {
            // No history has been saved yet.
        }
    }
}

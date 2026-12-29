using System.Text.Json;

namespace Taiye.Storage;

public record Entry(string Role, string Text, string? Image = null);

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
    private static readonly JsonSerializerOptions Options = new()
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true
    };

    public List<Chat> Load()
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var chats = JsonSerializer.Deserialize<List<Chat>>(stream, Options) ?? [];
            // Nullable annotations do not enforce collection element types.
            chats.RemoveAll(chat => chat is null || string.IsNullOrWhiteSpace(chat.Id) ||
                                    chat.Messages.Exists(message => message is null));
            return chats;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            return [];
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
            File.Move(temp, path, overwrite: true);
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
        }
        catch (DirectoryNotFoundException)
        {
            // No history has been saved yet.
        }
    }
}

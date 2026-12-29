using Taiye.Storage;

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

var root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString()));
try
{
    Check(DataDirectory.WindowsPath==@"D:\太爷", "Windows storage on D drive");
    if(OperatingSystem.IsLinux())
    {
        var temp=DataDirectory.PrepareLinux(root.FullName);
        Check(Path.GetDirectoryName(temp)==root.FullName && temp==DataDirectory.PrepareLinux(root.FullName),"stable user directory within temp");
        Check(File.GetUnixFileMode(temp)==(UnixFileMode)448,"0700 permissions for private temp history");
        var unsafeRoot=Directory.CreateDirectory(Path.Combine(root.FullName,"links"));
        Directory.CreateSymbolicLink(Path.Combine(unsafeRoot.FullName,Path.GetFileName(temp)),temp);
        try { DataDirectory.PrepareLinux(unsafeRoot.FullName); throw new Exception("symlink followed"); }
        catch(IOException) { Check(true,"reject symlink as data folder"); }
    }
    var folder = Path.Combine(root.FullName, "records");
    var history = new History(folder);
    history.Clear();
    Check(history.Load().Count == 0, "missing folder");

    const string image = "data:image/png;base64,iVBORw0KGgo=";
    var chat = new Chat
    {
        Title = "几何", Pinned = true, Updated = DateTime.UtcNow,
        Messages = [new Entry("user", "求面积", image), new Entry("assistant", "12")]
    };
    var second = new Chat();
    history.Save([chat, second]);
    var loaded = new History(folder).Load();
    Check(loaded.Count == 2 && Guid.TryParse(loaded[0].Id, out _) && loaded[0].Id == chat.Id &&
          loaded[1].Id != chat.Id && loaded[0].Title == "几何" && loaded[0].Pinned &&
          loaded[0].Updated == chat.Updated, "metadata and order");
    Check(loaded[0].Messages.SequenceEqual(chat.Messages), "text and image round trip");

    var path = Directory.GetFiles(folder).Single();
    var original = File.ReadAllText(path);
    using (var reader = new StreamReader(File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
    {
        history.Save([second]);
        Check(reader.ReadToEnd() == original, "replacement preserves open snapshot");
    }
    Check(history.Load().Single().Id == second.Id, "deleted chat stays deleted");

    foreach (var broken in new[] { "[{", "null", "[null]", """[{"Messages":null}]""", """[{"Messages":[null]}]""" })
    {
        File.WriteAllText(path, broken);
        Check(history.Load().Count == 0 && File.ReadAllText(path) == broken, $"corrupt history: {broken}");
    }

    history.Save([chat]);
    var other = Path.Combine(folder, "unrelated.txt");
    File.WriteAllText(other, "keep");
    history.Clear();
    history.Clear();
    Check(!File.Exists(path) && history.Load().Count == 0 && File.Exists(other), "targeted, idempotent clear");

    Directory.CreateDirectory(path);
    try
    {
        history.Save([chat]);
        throw new Exception("write failure hidden");
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        Check(Directory.GetFiles(folder).Single() == other, "failed replacement leaves no temporary copy");
    }
}
finally
{
    root.Delete(recursive: true);
}

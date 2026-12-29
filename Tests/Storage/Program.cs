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
    if (OperatingSystem.IsWindows())
    {
        using var reader = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            history.Save([chat]);
            throw new Exception("replaced a file without delete sharing");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Check(history.Load().Single().Id == second.Id && Directory.GetFiles(folder).Single() == path,
                  "blocked replacement preserves history and removes the temporary file");
        }
    }

    foreach (var broken in new[] { "[{", "null", "[null]", """[{"Messages":null}]""", """[{"Messages":[null]}]""" })
    {
        File.WriteAllText(path, broken);
        Check(history.Load().Count == 0 && File.ReadAllText(path) == broken, $"corrupt history: {broken}");
        history.Save([chat]);
        Check(history.Load().Single().Id == chat.Id &&
              Directory.GetFiles(folder, "history.json.corrupt.*.bak").Any(file => File.ReadAllText(file) == broken),
              "saving preserves the damaged file and writes the new history");
    }

    history.Save([chat]);
    Check(Directory.GetFiles(folder, "history.json.corrupt.*.bak").Length == 5, "valid saves do not create backups");
    var other = Path.Combine(folder, "history.json.corrupt.unrelated.bak");
    File.WriteAllText(other, "keep");
    history.Clear();
    history.Clear();
    Check(history.Load().Count == 0 && Directory.GetFiles(folder).Single() == other, "clear removes history and backups only");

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

    var creds = new CredentialStore(folder);
    creds.Save(new Dictionary<string, SavedCredential> { ["OpenAI"] = new("https://api.openai.com/v1", "sk-secret-roundtrip-12345") });
    var loadedCreds = creds.Load();
    Check(loadedCreds.TryGetValue("OpenAI", out var savedCred) && savedCred.Key == "sk-secret-roundtrip-12345", "credential store round trip");
    if (OperatingSystem.IsWindows())
        Check(!File.ReadAllText(Path.Combine(folder, "credentials.dat")).Contains("sk-secret-roundtrip-12345"), "Windows DPAPI stores ciphertext without plaintext key");
    creds.Clear();
    Check(creds.Load().Count == 0, "credential store clear removes saved keys");

    var memStore = new LearningMemory(folder);
    var snap = new MemorySnapshot();
    LearningMemory.AddOrUpdateFact(snap, "goal", "备战 2027 高考数学");
    var m = LearningMemory.AddMistake(snap, "数学", "定积分换元", "计算积分", "漏换上下限", "换元必换限");
    var t0 = new DateTime(2026, 12, 30, 10, 0, 0);
    m.RecordReview(5, t0);
    Check(m.Repetitions == 1 && m.IntervalDays == 1 && m.NextReviewAt == t0.AddDays(1), "SM-2 first perfect review sets 1-day interval");
    m.RecordReview(5, t0.AddDays(1));
    Check(m.Repetitions == 2 && m.IntervalDays == 6, "SM-2 second perfect review sets 6-day interval");
    m.RecordReview(1, t0.AddDays(7));
    Check(m.Repetitions == 0 && m.IntervalDays == 1, "SM-2 forgotten review resets repetitions");
    memStore.Save(snap);
    var reloadedMem = memStore.Load();
    Check(reloadedMem.Facts.Count == 1 && reloadedMem.Mistakes.Count == 1 &&
        LearningMemory.BuildPromptSummary(reloadedMem).Contains("定积分换元") &&
        LearningMemory.Recall(reloadedMem, "数学").Contains("漏换上下限"), "learning memory and mistake book round trip");
    memStore.Clear();
    Check(memStore.Load().Mistakes.Count == 0, "learning memory clear removes file");

    // Configurable data directory & safe migration checks
    Check(Path.IsPathFullyQualified(DataDirectory.DefaultPath()), "DefaultPath returns fully qualified OS data path");
    var cfgPointer = Path.Combine(root.FullName, "pointer", "storage.json");
    var srcDir = Path.Combine(root.FullName, "src-data");
    var dstDir = Path.Combine(root.FullName, "dst-data");
    Directory.CreateDirectory(srcDir);
    new History(srcDir).Save([chat]);
    File.WriteAllText(Path.Combine(srcDir, "preferences.json"), """{"Model":"demo"}""");
    new LearningMemory(srcDir).Save(snap);
    var migrated = DataDirectory.Migrate(srcDir, dstDir, cfgPointer);
    Check(migrated == Path.GetFullPath(dstDir) &&
          File.Exists(Path.Combine(dstDir, "history.json")) &&
          File.Exists(Path.Combine(dstDir, "preferences.json")) &&
          File.Exists(Path.Combine(dstDir, "memory.json")) &&
          File.Exists(Path.Combine(srcDir, "history.json")) &&
          DataDirectory.Open(cfgPointer) == Path.GetFullPath(dstDir),
          "DataDirectory.Migrate copies files safely, keeps originals, and persists custom folder");
    try
    {
        DataDirectory.Migrate(dstDir, "relative-not-allowed", cfgPointer);
        throw new Exception("relative path accepted");
    }
    catch (ArgumentException) { Check(true, "DataDirectory.Migrate rejects relative paths"); }
}
finally
{
    root.Delete(recursive: true);
}

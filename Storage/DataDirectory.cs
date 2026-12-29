using System.Runtime.InteropServices;
using System.Text.Json;

namespace Taiye.Storage;

public static class DataDirectory
{
    public const string WindowsPath = @"D:\太爷";
    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private static readonly string[] KnownDataFiles =
    [
        "history.json",
        "preferences.json",
        "credentials.dat",
        "memory.json"
    ];

    private sealed record StoragePointer(string? Path);

    [DllImport("libc")]
    private static extern uint geteuid();

    public static string DefaultPath()
    {
        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrWhiteSpace(localAppData)
                ? WindowsPath
                : Path.Combine(localAppData, "Taiye");
        }
        var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrWhiteSpace(xdgData) && Path.IsPathFullyQualified(xdgData))
            return Path.Combine(xdgData, "taiye");
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(local)
            ? Path.Combine(Path.GetTempPath(), $"taiye-{geteuid()}")
            : Path.Combine(local, "taiye");
    }

    public static string ConfigFilePath()
    {
        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(string.IsNullOrWhiteSpace(localAppData) ? Path.GetTempPath() : localAppData, "Taiye", "storage.json");
        }
        var xdgConfig = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (!string.IsNullOrWhiteSpace(xdgConfig) && Path.IsPathFullyQualified(xdgConfig))
            return Path.Combine(xdgConfig, "taiye", "storage.json");
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(string.IsNullOrWhiteSpace(appData) ? Path.GetTempPath() : appData, "taiye", "storage.json");
    }

    public static string? LoadCustomPath(string? configFileOverride = null)
    {
        var cfg = configFileOverride ?? ConfigFilePath();
        try
        {
            if (!File.Exists(cfg)) return null;
            var pointer = JsonSerializer.Deserialize<StoragePointer>(File.ReadAllText(cfg));
            var raw = pointer?.Path?.Trim();
            if (string.IsNullOrWhiteSpace(raw) || !Path.IsPathFullyQualified(raw)) return null;
            return Path.GetFullPath(raw);
        }
        catch { return null; }
    }

    public static void SaveCustomPath(string? folder, string? configFileOverride = null)
    {
        var cfg = configFileOverride ?? ConfigFilePath();
        if (string.IsNullOrWhiteSpace(folder))
        {
            if (File.Exists(cfg)) File.Delete(cfg);
            return;
        }
        var full = Path.GetFullPath(folder.Trim());
        if (!Path.IsPathFullyQualified(full))
            throw new ArgumentException("请填写完整的绝对路径。");
        var parent = Path.GetDirectoryName(cfg);
        if (!string.IsNullOrEmpty(parent))
            EnsurePrivateDirectory(parent);
        var temp = $"{cfg}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(new StoragePointer(full)));
            File.Move(temp, cfg, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    public static string PrepareLinux(string tempRoot)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        var path = Path.Combine(tempRoot, $"taiye-{geteuid()}");
        var directory = Directory.CreateDirectory(path, Private);
        if (directory.LinkTarget != null || File.GetUnixFileMode(path) != Private)
            throw new IOException("Temporary data folder is not private.");
        return path;
    }

    // Resolves the active data folder with zero data loss for existing users:
    // 1. User-configured custom folder (storage.json) if valid & writable.
    // 2. On Windows: existing legacy D:\太爷 if it already holds data; otherwise standard %LocalAppData%\Taiye (works on C-only PCs!).
    // 3. On Linux: standard ~/.local/share/taiye (0700), falling back to private temp folder if unavailable.
    public static string? Open(string? configFileOverride = null)
    {
        if (LoadCustomPath(configFileOverride) is { } custom && TryOpenWritable(custom) is { } openedCustom)
            return openedCustom;

        if (OperatingSystem.IsWindows())
        {
            if (HasExistingData(WindowsPath) && TryOpenWritable(WindowsPath) is { } legacy)
                return legacy;
            if (TryOpenWritable(DefaultPath()) is { } stdWin)
                return stdWin;
            return TryOpenWritable(WindowsPath);
        }

        if (TryOpenWritable(DefaultPath()) is { } stdUnix)
            return stdUnix;
        try
        {
            var fallback = PrepareLinux(Path.GetTempPath());
            return TryOpenWritable(fallback);
        }
        catch { return null; }
    }

    // Validates target folder writability, safely copies existing data files (preserving originals),
    // and persists the new path in storage.json so future launches automatically use it.
    public static string Migrate(string? currentFolder, string targetFolder, string? configFileOverride = null)
    {
        if (string.IsNullOrWhiteSpace(targetFolder))
            throw new ArgumentException("请选择有效的数据目录路径。");
        var trimmed = targetFolder.Trim();
        if (!Path.IsPathFullyQualified(trimmed))
            throw new ArgumentException("请填写完整的绝对路径（例如 D:\\TaiyeData）。");
        var targetFull = Path.GetFullPath(trimmed);
        var verified = TryOpenWritable(targetFull)
            ?? throw new IOException("所选目录不可写或受权限限制，请更换其他位置。");

        if (!string.IsNullOrWhiteSpace(currentFolder))
        {
            var sourceFull = Path.GetFullPath(currentFolder);
            if (!PathsEqual(sourceFull, verified) && Directory.Exists(sourceFull))
            {
                foreach (var name in KnownDataFiles)
                    CopyFileAtomically(Path.Combine(sourceFull, name), Path.Combine(verified, name));
                foreach (var backup in Directory.EnumerateFiles(sourceFull, "history.json.corrupt.*.bak"))
                    CopyFileAtomically(backup, Path.Combine(verified, Path.GetFileName(backup)));
            }
        }

        SaveCustomPath(verified, configFileOverride);
        return verified;
    }

    public static string ResetToDefault(string? currentFolder, string? configFileOverride = null)
    {
        var def = DefaultPath();
        var migrated = Migrate(currentFolder, def, configFileOverride);
        // If legacy D:\太爷 doesn't hold data, clearing storage.json lets Open() resolve DefaultPath() cleanly.
        // If legacy D:\太爷 still has files, keep DefaultPath() saved so restarts stay on the chosen default.
        if (!OperatingSystem.IsWindows() || !HasExistingData(WindowsPath))
            SaveCustomPath(null, configFileOverride);
        return migrated;
    }

    private static bool HasExistingData(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return false;
            return KnownDataFiles.Any(f => File.Exists(Path.Combine(folder, f)));
        }
        catch { return false; }
    }

    private static string? TryOpenWritable(string folder)
    {
        try
        {
            var dir = EnsurePrivateDirectory(folder);
            if (dir.LinkTarget != null) return null;
            var probe = Path.Combine(dir.FullName, ".taiye-probe-" + Path.GetRandomFileName());
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            return dir.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return null;
        }
    }

    private static DirectoryInfo EnsurePrivateDirectory(string path)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            var dir = Directory.CreateDirectory(path, Private);
            if (dir.LinkTarget != null) throw new IOException("Refusing symlink data folder.");
            return dir;
        }
        return Directory.CreateDirectory(path);
    }

    private static void CopyFileAtomically(string source, string dest)
    {
        if (!File.Exists(source)) return;
        var temp = $"{dest}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.Copy(source, temp, overwrite: true);
            File.Move(temp, dest, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    private static bool PathsEqual(string a, string b) =>
        string.Equals(
            a.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            b.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}

using System.Runtime.InteropServices;

namespace Taiye.Storage;

public static class DataDirectory
{
    public const string WindowsPath = @"D:\太爷";
    private const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    [DllImport("libc")]
    private static extern uint geteuid();

    public static string PrepareLinux(string tempRoot)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        var path = Path.Combine(tempRoot, $"taiye-{geteuid()}");
        var directory = Directory.CreateDirectory(path, Private);
        if (directory.LinkTarget != null || File.GetUnixFileMode(path) != Private)
            throw new IOException("Temporary data folder is not private.");
        return path;
    }

    // An absent D: or unsafe temp folder must not redirect history beside the binary.
    public static string? Open()
    {
        try
        {
            var path = OperatingSystem.IsWindows()
                ? Directory.CreateDirectory(WindowsPath).FullName
                : PrepareLinux(Path.GetTempPath());
            using var probe = new FileStream(Path.Combine(path, Path.GetRandomFileName()),
                FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }
}

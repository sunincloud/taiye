using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Text;

namespace Taiye.Storage;

internal static class WindowsRename
{
    private const uint DeleteAccess = 0x00010000;
    private const uint OpenExisting = 3;
    private const int FileRenameInfoEx = 22;
    private const int ReplaceIfExists = 1;
    private const int PosixSemantics = 2;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share,
        IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int infoClass,
        byte[] buffer, int size);

    // FileRenameInfoEx keeps existing readers on the old file while new opens see the replacement.
    internal static bool TryReplace(string source, string destination)
    {
        using var handle = CreateFile(source, DeleteAccess, FileShare.ReadWrite | FileShare.Delete,
            IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid) return false;

        // FILE_RENAME_INFO has a pointer-aligned, null RootDirectory before the variable-length name.
        int lengthOffset = 2 * IntPtr.Size;
        int nameOffset = lengthOffset + sizeof(int);
        int nameLength = Encoding.Unicode.GetByteCount(destination);
        var buffer = new byte[nameOffset + nameLength];
        BitConverter.TryWriteBytes(buffer, ReplaceIfExists | PosixSemantics);
        BitConverter.TryWriteBytes(buffer.AsSpan(lengthOffset), nameLength);
        Encoding.Unicode.GetBytes(destination, buffer.AsSpan(nameOffset));
        return SetFileInformationByHandle(handle, FileRenameInfoEx, buffer, buffer.Length);
    }
}

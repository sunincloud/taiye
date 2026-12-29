using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Taiye.Storage;

public sealed record SavedCredential(string Address, string Key);

// Stores per-provider credentials outside the executable directory so restarts and app updates preserve them.
// On Windows, data is encrypted at rest with the current user's OS-managed DPAPI key (zero plaintext on disk).
// On Linux/macOS, the file is created with strict 0600 owner-only permissions.
public sealed class CredentialStore(string folder)
{
    private readonly string path = Path.Combine(Path.GetFullPath(folder), "credentials.dat");
    private static readonly byte[] Entropy = "Taiye.CredentialStore.v1"u8.ToArray();

    public Dictionary<string, SavedCredential> Load()
    {
        try
        {
            if (!File.Exists(path)) return new();
            var raw = File.ReadAllBytes(path);
            if (raw.Length == 0) return new();
            var plain = OperatingSystem.IsWindows() ? UnprotectWindows(raw) : raw;
            if (plain == null) return new();
            return JsonSerializer.Deserialize<Dictionary<string, SavedCredential>>(plain) ?? new();
        }
        catch
        {
            return new();
        }
    }

    public void Save(IReadOnlyDictionary<string, SavedCredential> credentials)
    {
        if (credentials.Count == 0) { Clear(); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var plain = JsonSerializer.SerializeToUtf8Bytes(credentials);
        var payload = OperatingSystem.IsWindows() ? ProtectWindows(plain) : plain;
        var temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temp, payload);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            try
            {
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception ex) when (OperatingSystem.IsWindows() && ex is UnauthorizedAccessException or IOException)
            {
                if (!WindowsRename.TryReplace(temp, path)) throw;
            }
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public void Clear()
    {
        try { File.Delete(path); }
        catch (DirectoryNotFoundException) { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn, string? szDataDescr, ref DataBlob pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn, IntPtr ppszDataDescr, ref DataBlob pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private const int CryptProtectUiForbidden = 0x1;

    private static byte[] ProtectWindows(byte[] plain)
    {
        var input = AllocBlob(plain);
        var entropy = AllocBlob(Entropy);
        DataBlob output = default;
        try
        {
            if (!CryptProtectData(ref input, "Taiye Credentials", ref entropy, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output))
                throw new IOException($"DPAPI encryption failed ({Marshal.GetLastWin32Error()}).");
            var result = new byte[output.cbData];
            Marshal.Copy(output.pbData, result, 0, result.Length);
            return result;
        }
        finally
        {
            FreeInput(ref input);
            FreeInput(ref entropy);
            if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
        }
    }

    private static byte[]? UnprotectWindows(byte[] cipher)
    {
        var input = AllocBlob(cipher);
        var entropy = AllocBlob(Entropy);
        DataBlob output = default;
        try
        {
            if (!CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output))
                return null;
            var result = new byte[output.cbData];
            Marshal.Copy(output.pbData, result, 0, result.Length);
            return result;
        }
        finally
        {
            FreeInput(ref input);
            FreeInput(ref entropy);
            if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
        }
    }

    private static DataBlob AllocBlob(byte[] bytes)
    {
        if (bytes.Length == 0) return default;
        var ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return new DataBlob { cbData = bytes.Length, pbData = ptr };
    }

    private static void FreeInput(ref DataBlob blob)
    {
        if (blob.pbData == IntPtr.Zero) return;
        Marshal.FreeHGlobal(blob.pbData);
        blob.pbData = IntPtr.Zero;
    }
}

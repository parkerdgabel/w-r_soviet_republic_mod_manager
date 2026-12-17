using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Wrsr.ModManager.Services.Library;

/// <summary>
/// Creates and inspects directory links. On Windows these are NTFS junctions, which need no
/// administrator rights or Developer Mode (unlike symbolic links); elsewhere they are symlinks.
/// </summary>
internal static class DirectoryLink
{
    /// <summary>Creates a link at <paramref name="linkPath"/> pointing to <paramref name="targetPath"/>.</summary>
    public static void Create(string linkPath, string targetPath)
    {
        var target = Path.GetFullPath(targetPath);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(linkPath))!);

        if (OperatingSystem.IsWindows())
        {
            CreateJunction(linkPath, target);
        }
        else
        {
            Directory.CreateSymbolicLink(linkPath, target);
        }
    }

    /// <summary>True when the path is a junction or symbolic link (even a dangling one).</summary>
    public static bool IsLink(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            return (info.Exists || info.LinkTarget is not null) && info.Attributes.HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The folder a link points to, or null when the path is not a link.</summary>
    public static string? GetTarget(string path)
    {
        try
        {
            var target = new DirectoryInfo(path).LinkTarget;
            if (target is null)
            {
                return null;
            }

            // Junction targets may come back in NT form (\??\C:\…).
            if (target.StartsWith(@"\??\", StringComparison.Ordinal))
            {
                target = target[4..];
            }

            return Path.GetFullPath(target, Path.GetDirectoryName(Path.GetFullPath(path))!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Removes the link itself; the folder it points to is left untouched.</summary>
    public static void Remove(string linkPath)
    {
        // Non-recursive on purpose: this deletes the link, never the target's content.
        Directory.Delete(linkPath, recursive: false);
    }

    [SupportedOSPlatform("windows")]
    private static void CreateJunction(string junctionPath, string target)
    {
        const uint genericWrite = 0x40000000;
        const uint openExisting = 3;
        const uint backupSemantics = 0x02000000;
        const uint openReparsePoint = 0x00200000;
        const uint setReparsePoint = 0x000900A4;
        const uint mountPointTag = 0xA0000003;

        Directory.CreateDirectory(junctionPath);
        try
        {
            using var handle = CreateFileW(
                junctionPath,
                genericWrite,
                FileShare.ReadWrite | FileShare.Delete,
                IntPtr.Zero,
                openExisting,
                backupSemantics | openReparsePoint,
                IntPtr.Zero);

            if (handle.IsInvalid)
            {
                throw new IOException($"Could not open '{junctionPath}' to create a junction (error {Marshal.GetLastPInvokeError()}).");
            }

            // REPARSE_DATA_BUFFER for a mount point: an 8-byte header, four 16-bit offsets and lengths,
            // then the NT path ("substitute name") and the display path, each null-terminated UTF-16.
            var substitute = Encoding.Unicode.GetBytes(@"\??\" + target);
            var print = Encoding.Unicode.GetBytes(target);
            var dataLength = 8 + substitute.Length + 2 + print.Length + 2;
            var buffer = new byte[8 + dataLength];
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(0), mountPointTag);
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(4), (ushort)dataLength);
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(8), 0);
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(10), (ushort)substitute.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(12), (ushort)(substitute.Length + 2));
            BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(14), (ushort)print.Length);
            substitute.CopyTo(buffer, 16);
            print.CopyTo(buffer, 16 + substitute.Length + 2);

            if (!DeviceIoControl(handle, setReparsePoint, buffer, buffer.Length, IntPtr.Zero, 0, out _, IntPtr.Zero))
            {
                throw new IOException($"Could not create a junction at '{junctionPath}' (error {Marshal.GetLastPInvokeError()}).");
            }
        }
        catch
        {
            // Do not leave an empty folder behind that would look like a foreign mod.
            try
            {
                Directory.Delete(junctionPath, recursive: false);
            }
            catch (IOException)
            {
            }

            throw;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [SupportedOSPlatform("windows")]
    private static extern SafeFileHandle CreateFileW(
        string fileName,
        uint desiredAccess,
        FileShare shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [SupportedOSPlatform("windows")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint controlCode,
        byte[] inBuffer,
        int inBufferSize,
        IntPtr outBuffer,
        int outBufferSize,
        out int bytesReturned,
        IntPtr overlapped);
}

using System.ComponentModel;
using Microsoft.Win32.SafeHandles;

namespace DesktopOrganizer;

internal static class DesktopItemRename
{
    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();
    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"
    };

    internal static string? ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "请输入新名称。";
        if (name.Length > 255) return "名称最多可包含 255 个字符。";
        if (name.IndexOfAny(InvalidNameChars) >= 0) return "名称中含有 Windows 不允许的字符。";
        if (name.EndsWith(' ') || name.EndsWith('.')) return "名称不能以空格或句点结尾。";

        int dot = name.IndexOf('.');
        string stem = (dot < 0 ? name : name[..dot]).TrimEnd(' ');
        bool numberedDevice = stem.Length == 4 && "123456789¹²³".Contains(stem[3]) &&
            (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
             stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase));
        return numberedDevice || ReservedDeviceNames.Contains(stem) ? "此名称由 Windows 保留，请换一个名称。" : null;
    }

    internal static bool MatchesIdentity(string path, string expectedIdentity)
    {
        using SafeFileHandle handle = NativeMethods.OpenDesktopRenameItem(path, forRename: false);
        return NativeMethods.TryGetFileIdentity(handle, out string? identity) &&
            string.Equals(identity, expectedIdentity, StringComparison.Ordinal);
    }

    internal static void Execute(string sourcePath, string newName, string expectedIdentity)
    {
        if (ValidateName(newName) is string error) throw new ArgumentException(error, nameof(newName));
        if (!Path.IsPathFullyQualified(sourcePath)) throw new ArgumentException("项目需要完整路径。", nameof(sourcePath));
        string source = Path.GetFullPath(sourcePath);
        string parent = Path.GetDirectoryName(source) ?? throw new IOException("不能重命名磁盘根目录。");
        using SafeFileHandle handle = NativeMethods.OpenDesktopRenameItem(source, forRename: true);
        if (handle.IsInvalid) throw NativeMethods.GetDesktopRenameError();
        if (!NativeMethods.TryGetFileIdentity(handle, out string? identity) ||
            !string.Equals(identity, expectedIdentity, StringComparison.Ordinal))
        {
            throw new IOException("项目已变更，或此链接的身份无法确认，请刷新后重试。");
        }

        if (!string.Equals(Path.GetFileName(source), newName, StringComparison.Ordinal))
        {
            NativeMethods.RenameDesktopItemHandle(handle, Path.Combine(parent, newName));
        }
    }
}

internal static partial class NativeMethods
{
    private const uint FileDeleteAccess = 0x00010000;
    private const uint FileFlagOpenReparsePoint = 0x00200000;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle handle,
        FileInfoByHandleClass informationClass, byte[] information, uint bufferSize);

    internal static SafeFileHandle OpenDesktopRenameItem(string path, bool forRename) =>
        CreateFileW(path, forRename ? FileDeleteAccess : 0,
            forRename ? FileShareRead | FileShareWrite : FileShareRead | FileShareWrite | FileShareDelete,
            IntPtr.Zero, OpenExisting, FileFlagBackupSemantics | FileFlagOpenReparsePoint, IntPtr.Zero);

    internal static void RenameDesktopItemHandle(SafeFileHandle handle, string destination)
    {
        // FILE_RENAME_INFO 的前两个字段为零：不覆盖已有项目，目标使用绝对路径。
        // DWORD 标志字之后是按指针对齐的 RootDirectory，然后是字节数和 UTF-16 路径。
        int lengthOffset = 2 * IntPtr.Size;
        int nameOffset = lengthOffset + sizeof(uint);
        var nameBytes = MemoryMarshal.AsBytes(destination.AsSpan());
        byte[] buffer = new byte[nameOffset + nameBytes.Length + sizeof(char)];
        BitConverter.TryWriteBytes(buffer.AsSpan(lengthOffset), nameBytes.Length);
        nameBytes.CopyTo(buffer.AsSpan(nameOffset));
        if (!SetFileInformationByHandle(handle, FileInfoByHandleClass.FileRenameInfo, buffer, (uint)buffer.Length))
        {
            throw GetDesktopRenameError();
        }
    }

    internal static IOException GetDesktopRenameError()
    {
        var error = new Win32Exception(Marshal.GetLastPInvokeError());
        return new IOException(error.NativeErrorCode is 80 or 183 ? "此目录已有同名项目，请换一个名称。" : error.Message, error);
    }
}

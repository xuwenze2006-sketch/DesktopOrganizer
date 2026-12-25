namespace DesktopOrganizer;

/// <summary>桌面扫描和撤销回填共用的文件身份读取及持久化路径约定。</summary>
internal static class DesktopItemIdentityReader
{
    internal static DesktopItemIdentityInfo ReadFile(string fullPath, out FileAttributes? knownAttributes)
    {
        knownAttributes = null;
        string normalizedPath = NormalizePersistedPath(fullPath);
        bool isDirectory = false;
        long? creationTimeUtcTicks = null;
        long? lastWriteTimeUtcTicks = null;

        try
        {
            // 只缓存本次调用的元数据，避免类型和两个时间分别查询文件系统。
            var metadata = new FileInfo(fullPath);
            metadata.Refresh();
            FileAttributes attributes = metadata.Attributes;
            // FileInfo 对缺失路径返回 -1；其中包含 Directory 位，不能当作已知目录。
            if (attributes != (FileAttributes)(-1))
            {
                isDirectory = attributes.HasFlag(FileAttributes.Directory);
                knownAttributes = attributes;
                DateTime creationTimeUtc = metadata.CreationTimeUtc;
                if (creationTimeUtc > DateTime.UnixEpoch)
                {
                    creationTimeUtcTicks = creationTimeUtc.Ticks;
                }
                DateTime lastWriteTimeUtc = metadata.LastWriteTimeUtc;
                if (lastWriteTimeUtc > DateTime.UnixEpoch)
                {
                    lastWriteTimeUtcTicks = lastWriteTimeUtc.Ticks;
                }
            }
        }
        catch (Exception exception) when (
            exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Shell 可能正在替换文件；FileId 仍可独立尝试，下一次刷新会补齐元数据。
        }

        _ = NativeMethods.TryGetFileIdentity(fullPath, out string? fileId);
        return new DesktopItemIdentityInfo
        {
            Kind = DesktopItemKind.FileSystem,
            LastKnownPath = normalizedPath,
            FileId = fileId,
            CreationTimeUtcTicks = creationTimeUtcTicks,
            LastWriteTimeUtcTicks = lastWriteTimeUtcTicks,
            IsDirectory = isDirectory
        };
    }

    internal static DesktopItemIdentityInfo FromShell(
        string encodedLocation,
        string parsingName,
        bool isFolder)
    {
        return new DesktopItemIdentityInfo
        {
            Kind = DesktopItemKind.ShellNamespace,
            LastKnownPath = encodedLocation,
            ShellParsingName = parsingName,
            IsDirectory = isFolder
        };
    }

    internal static string NormalizePersistedPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        string trimmed = path.Trim();
        if (ShellItemLocation.TryDecode(trimmed, out _, out _))
        {
            return trimmed;
        }

        try
        {
            return Path.GetFullPath(trimmed);
        }
        catch (Exception exception) when (
            exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return trimmed;
        }
    }

    internal static bool PathsEqual(string? first, string? second)
    {
        if (string.Equals(first, second, StringComparison.Ordinal))
            return true;
        string normalizedFirst = NormalizePersistedPath(first);
        string normalizedSecond = NormalizePersistedPath(second);
        return ShellItemLocation.AreEquivalent(normalizedFirst, normalizedSecond);
    }
}

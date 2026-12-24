namespace DesktopOrganizer;

/// <summary>仅枚举物理桌面的直属项。回收站由独立组件处理，不参与普通桌面扫描。</summary>
internal static class DesktopDirectoryScanner
{
    internal static (Dictionary<string, string> Items, bool Complete) Scan(
        DesktopPathSnapshot paths, CancellationToken token,
        Func<string, IEnumerable<string>>? enumerate = null)
    {
        token.ThrowIfCancellationRequested();
        var items = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? user = paths.UserDesktop.Path;
        string? common = paths.CommonDesktop.Path;
        if (!paths.IsAvailable || string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(common))
            return (items, false);

        enumerate ??= Directory.EnumerateFileSystemEntries;
        try
        {
            // 路径解析器已规范化并检查目录。路径相同时只枚举一次，避免合并两个时刻的数据。
            if (!string.Equals(common, user, StringComparison.OrdinalIgnoreCase))
                ReadDirectory(common);
            ReadDirectory(user);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            token.ThrowIfCancellationRequested();
            // 任何一侧读取中断都不能把另一侧当作完整桌面，也无需再为部分结果读取身份。
            items.Clear();
            return (items, false);
        }
        token.ThrowIfCancellationRequested();
        return (items, true);

        void ReadDirectory(string directory)
        {
            token.ThrowIfCancellationRequested();
            foreach (string path in enumerate(directory))
            {
                token.ThrowIfCancellationRequested();
                string name = Path.GetFileName(path);
                if (string.IsNullOrWhiteSpace(name) || name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    continue;

                // 索引器只会改值。用户桌面覆盖公共项时也要沿用用户文件名的大小写。
                if (!items.TryAdd(name, path))
                {
                    items.Remove(name);
                    items.Add(name, path);
                }
            }
        }
    }
}

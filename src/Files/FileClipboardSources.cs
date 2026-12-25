namespace DesktopOrganizer;

/// <summary>复制和粘贴共用源文件核验。只接收已脱离界面的数据，链接按链接本身核对。</summary>
internal static class FileClipboardSources
{
    internal static bool IsBatch(int count) => count > 4;

    internal static string? ReadIdentity(string path) =>
        NativeMethods.TryGetFileIdentity(path, out string? id, openReparsePoint: true) ? id : null;

    internal static Task<Dictionary<string, string>> CaptureAsync(string[] paths,
        IReadOnlyDictionary<string, string>? expected, CancellationToken token,
        Func<string, string?>? readIdentity = null)
    {
        readIdentity ??= ReadIdentity;
        return IsBatch(paths.Length) ? Task.Run(Capture, token) : Task.FromResult(Capture());

        Dictionary<string, string> Capture()
        {
            var sources = new Dictionary<string, string>(paths.Length, StringComparer.Ordinal);
            foreach (string path in paths)
            {
                token.ThrowIfCancellationRequested();
                if (sources.ContainsKey(path)) continue;
                if (!Path.IsPathFullyQualified(path) || readIdentity(path) is not { Length: > 0 } id)
                    throw new IOException("无法核实源项目，请刷新后重新复制。");
                if (expected != null && (!expected.TryGetValue(path, out string? original) || original != id))
                    throw new IOException($"源项目已变化，请重新复制。“{Path.GetFileName(path)}”已不是原项目。");
                sources.Add(path, id);
            }
            if (expected != null && sources.Count != expected.Count)
                throw new IOException("剪贴板中的项目已变化，请重新复制。");
            return sources;
        }
    }
}

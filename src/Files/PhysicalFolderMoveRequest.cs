namespace DesktopOrganizer;

internal enum PhysicalFolderTarget { Allowed, Self, Descendant, OtherRoot }

/// <summary>拖入真实文件夹时，确认前固定源、目标身份与改名授权范围，排队时再确定最终路径。</summary>
internal sealed class PhysicalFolderMoveRequest
{
    private readonly string _originalDestination;
    public string SourcePath { get; }
    public string TargetFolderPath { get; }
    public string SourceIdentity { get; }
    public string TargetFolderIdentity { get; }
    public string SourceName { get; }
    public bool AllowAutoRename { get; }

    public PhysicalFolderMoveRequest(string sourcePath, string targetFolderPath, string sourceIdentity, string targetFolderIdentity)
    {
        SourcePath = sourcePath;
        TargetFolderPath = targetFolderPath;
        SourceIdentity = sourceIdentity;
        TargetFolderIdentity = targetFolderIdentity;
        SourceName = Path.GetFileName(Path.TrimEndingDirectorySeparator(sourcePath));
        _originalDestination = Path.Combine(targetFolderPath, SourceName);
        AllowAutoRename = Path.Exists(_originalDestination);
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    public static bool SamePath(string first, string second) =>
        string.Equals(Normalize(first), Normalize(second), StringComparison.OrdinalIgnoreCase);

    public static PhysicalFolderTarget ClassifyTarget(string sourcePath, string targetFolderPath, out string target)
    {
        string source = Normalize(sourcePath);
        target = Normalize(targetFolderPath);
        if (source.Equals(target, StringComparison.OrdinalIgnoreCase)) return PhysicalFolderTarget.Self;
        if (!string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase))
            return PhysicalFolderTarget.OtherRoot;

        string prefix = Path.EndsInDirectorySeparator(source) ? source : source + Path.DirectorySeparatorChar;
        return target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? PhysicalFolderTarget.Descendant : PhysicalFolderTarget.Allowed;
    }

    public bool TryPlan(out string destination, out string error)
    {
        destination = string.Empty;
        error = CheckEndpoints(default, out bool directory) ?? string.Empty;
        if (error.Length > 0) return false;

        if (!Path.Exists(_originalDestination))
        {
            destination = _originalDestination;
            return true;
        }
        if (!AllowAutoRename)
        {
            error = "目标文件夹中已存在同名项目";
            return false;
        }
        destination = FindAvailablePath(directory);
        if (destination.Length > 0) return true;
        error = "未找到可用的目标名称";
        return false;
    }

    // 账本和路径预留都已绑定到同一目标，执行时不能临时改名。
    public string? CheckBeforeMove(string destination, CancellationToken token, out bool directory)
    {
        if (CheckEndpoints(token, out directory) is { } reason) return reason;
        if (Path.Exists(destination)) return "预定目标位置已被占用，未执行移动";
        token.ThrowIfCancellationRequested();
        return null;
    }

    private string? CheckEndpoints(CancellationToken token, out bool directory)
    {
        token.ThrowIfCancellationRequested();
        directory = Directory.Exists(SourcePath);
        if (!directory && !File.Exists(SourcePath)) return "源项目已不存在";
        token.ThrowIfCancellationRequested();
        if (!FileOperationIdentityGuard.Matches(SourcePath, SourceIdentity))
            return "源项目已被替换，未执行移动";
        if (!Directory.Exists(TargetFolderPath)) return "目标文件夹已不存在";
        if (!FileOperationIdentityGuard.Matches(TargetFolderPath, TargetFolderIdentity))
            return "目标文件夹已被替换，未执行移动";
        return null;
    }

    private string FindAvailablePath(bool directory)
    {
        string stem = directory ? SourceName : Path.GetFileNameWithoutExtension(SourceName);
        string extension = directory ? string.Empty : Path.GetExtension(SourceName);
        for (int index = 2; index < 10_000; index++)
        {
            string candidate = Path.Combine(TargetFolderPath, $"{stem} ({index}){extension}");
            if (!Path.Exists(candidate)) return candidate;
        }

        string fallback = Path.Combine(TargetFolderPath, $"{stem}-{DateTime.Now:yyyyMMdd-HHmmss}{extension}");
        return Path.Exists(fallback) ? string.Empty : fallback;
    }
}

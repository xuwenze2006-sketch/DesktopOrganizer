namespace DesktopOrganizer;

public partial class MainWindow
{
    // 搜索索引只包含可检索字段。同一路径替换文件时索引可以复用，用户看到的行仍需单独核对。
    internal sealed record SearchTarget(string Name, string? Location, long? Revision, string? Workspace,
        DesktopItemIdentityInfo? Identity)
    {
        internal bool Matches(SearchTarget other) =>
            Name == other.Name && Location == other.Location && Revision == other.Revision && Workspace == other.Workspace &&
            (Identity == null ? other.Identity == null : other.Identity != null &&
                PathsEqual(Identity.LastKnownPath, other.Identity.LastKnownPath) &&
                ReviewedDesktopIdentityMatches(Identity, other.Identity));
    }

    internal SearchTarget CaptureSearchTarget(string name) =>
        new(name, _desktopItems.GetValueOrDefault(name), _desktopPaths?.Revision,
            _appLayout.ActiveWorkspaceId, _appLayout.ItemIdentities.GetValueOrDefault(name)?.Copy());

    internal string? SearchActionProblem(SearchTarget target, DesktopSearchResult displayed, DesktopSearchRequest request)
    {
        if (_isClosing || _desktopScanUnavailable || (_desktopPaths != null && !IsCurrentDesktop(_desktopPaths)))
            return "暂时无法确认桌面状态，请刷新后重试。";
        if (!_desktopItems.ContainsKey(target.Name))
            return $"“{target.Name}”已不在当前桌面，请刷新后重新选择。";
        if (_appLayout.UndoItemsAwaitingScan.Contains(target.Name) || IsFileOperationPending(displayed.Location))
            return "所选项目正在处理，请稍后刷新再试。";
        if (!target.Matches(CaptureSearchTarget(target.Name)) || target.Location != displayed.Location ||
            (_desktopSnapshotInitialized && (target.Identity == null || _desktopPaths == null)) ||
            (target.Identity is { } identity && (!PathsEqual(identity.LastKnownPath, displayed.Location) ||
                (identity.Kind != DesktopItemKind.ShellNamespace && _desktopPaths != null &&
                    !IsDesktopChild(_desktopPaths, displayed.Location)))) ||
            !GetLoadedDesktopSearchIndex().StillMatches(displayed, request))
            return "项目、分组或搜索条件已变化，请刷新后重新选择。";
        return null;
    }

    internal Task<bool> VerifySearchFileAsync(SearchTarget target, CancellationToken token) =>
        VerifyReviewedDesktopAsync(target.Revision, (paths, cancellation) =>
            target.Identity != null && target.Location != null &&
            TryReadReviewedDesktopFile(paths, target.Name, target.Location, target.Identity, out _, out _), token);
}

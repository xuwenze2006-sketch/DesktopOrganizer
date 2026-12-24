namespace DesktopOrganizer;

/// <summary>单个入口的运行状态。仅在界面线程修改，后台枚举由 Reads 使用独立配置快照执行。</summary>
internal sealed class FolderPortalRuntimeState(FolderPortalInfo owner)
{
    private readonly string _rootPath = owner.RootPath;
    private readonly string _rootIdentity = owner.RootIdentity;

    public bool Matches(FolderPortalInfo portal) =>
        ReferenceEquals(owner, portal) && _rootPath == portal.RootPath && _rootIdentity == portal.RootIdentity;

    public FolderPortalReadSession Reads { get; } = new();
    public FolderPortalNavigationHistory NavigationHistory { get; } = new();
    public CancellationTokenSource? PendingCommand { get; set; }
    public bool IsLoading => Reads.IsLoading;
    public bool IsStale { get; private set; }
    public string? ErrorMessage { get; private set; }
    public PortalReadResult? LastSuccessfulResult { get; private set; }
    public FolderPortalListView? View { get; set; }
    public ListBox? CurrentList => View?.List;
    public FrameworkElement? Navigation { get; set; }
    public string? PendingSelectionPath { get; private set; }
    private string? PendingSelectionRelativePath { get; set; }
    public bool WaitingForSelectionDirectory => IsLoading &&
        !SamePath(PendingSelectionRelativePath, LastSuccessfulResult?.CurrentRelativePath);

    public void CancelCommand()
    {
        PendingCommand?.Cancel();
        PendingCommand = null;
    }

    public void Cancel()
    {
        Reads.Cancel();
        CancelCommand();
    }

    public string BeginRead(string? requestedRelativePath, string? preferredSelectionPath)
    {
        CancelCommand();
        RememberVisitSelection();
        string requestedPath = string.IsNullOrWhiteSpace(requestedRelativePath) ? string.Empty : requestedRelativePath;
        if (!ShouldPreservePendingSelection(PendingSelectionPath, PendingSelectionRelativePath,
                requestedPath, preferredSelectionPath))
        {
            PendingSelectionPath = preferredSelectionPath;
            PendingSelectionRelativePath = string.IsNullOrWhiteSpace(preferredSelectionPath) ? null : requestedPath;
        }
        ErrorMessage = null;
        return requestedPath;
    }

    // 仅在宿主确认请求仍归属于该入口后调用。返回是否需要保存新目录。
    public bool ApplyRead(PortalReadResult result, FolderPortalNavigationHistory.Visit? historyTarget)
    {
        if (!result.Success)
        {
            if (!CanRetainPendingSelectionAfterFailedRead(PendingSelectionPath, PendingSelectionRelativePath,
                    LastSuccessfulResult?.CurrentRelativePath,
                    LastSuccessfulResult?.Entries.Select(entry => entry.FullPath) ?? Enumerable.Empty<string>()))
                ClearPendingSelection();
            IsStale = LastSuccessfulResult != null;
            ErrorMessage = string.IsNullOrWhiteSpace(result.ErrorMessage) ? "未能读取文件夹内容。" : result.ErrorMessage;
            return false;
        }

        // 等待期间用户可能改选，按离开时的选择记录旧目录。
        RememberVisitSelection();
        NavigationHistory.RecordSuccess(result.CurrentRelativePath, historyTarget);
        if (historyTarget != null)
        {
            PendingSelectionPath = historyTarget.RestoreSelection(result);
            PendingSelectionRelativePath = result.CurrentRelativePath;
        }
        else if (CurrentList == null && LastSuccessfulResult is { } previous &&
            SamePath(previous.CurrentRelativePath, result.CurrentRelativePath) &&
            SamePath(PendingSelectionRelativePath, result.CurrentRelativePath))
        {
            // 折叠期间没有列表执行行差异更新，按本次访问的文件身份复核选择。
            PendingSelectionPath = NavigationHistory.RecallSelection(result);
        }

        bool pathChanged = !SamePath(owner.CurrentRelativePath, result.CurrentRelativePath);
        owner.CurrentRelativePath = result.CurrentRelativePath;
        LastSuccessfulResult = result;
        IsStale = false;
        ErrorMessage = null;
        return pathChanged;
    }

    public void RememberVisitSelection()
    {
        if (LastSuccessfulResult is not { } result) return;
        if (CurrentList != null)
            NavigationHistory.RememberSelection(result.CurrentRelativePath,
                (CurrentList.SelectedItem as ListBoxItem)?.Tag as PortalDirectoryEntry);
        else if (SamePath(PendingSelectionRelativePath, result.CurrentRelativePath))
            NavigationHistory.RememberSelection(result.CurrentRelativePath,
                result.Entries.FirstOrDefault(entry => SamePath(entry.FullPath, PendingSelectionPath)));
    }

    public void RememberCollapsedSelection(string? selectedEntryPath)
    {
        // 收起后列表会被移除，导航指定的目录优先。
        if (!owner.IsCollapsed || string.IsNullOrWhiteSpace(selectedEntryPath) ||
            !string.IsNullOrWhiteSpace(PendingSelectionPath)) return;

        PendingSelectionPath = selectedEntryPath;
        PendingSelectionRelativePath = LastSuccessfulResult?.CurrentRelativePath ?? owner.CurrentRelativePath;
    }

    public void ClearPendingSelection()
    {
        PendingSelectionPath = null;
        PendingSelectionRelativePath = null;
    }

    internal static bool ShouldPreservePendingSelection(
        string? pendingSelectionPath, string? pendingSelectionRelativePath,
        string requestedRelativePath, string? preferredSelectionPath) =>
        string.IsNullOrWhiteSpace(preferredSelectionPath) &&
        !string.IsNullOrWhiteSpace(pendingSelectionPath) &&
        SamePath(pendingSelectionRelativePath, requestedRelativePath);

    internal static bool CanRetainPendingSelectionAfterFailedRead(
        string? pendingSelectionPath, string? pendingSelectionRelativePath,
        string? lastSuccessfulRelativePath, IEnumerable<string> lastSuccessfulEntryPaths) =>
        !string.IsNullOrWhiteSpace(pendingSelectionPath) &&
        SamePath(pendingSelectionRelativePath, lastSuccessfulRelativePath) &&
        lastSuccessfulEntryPaths.Any(path => SamePath(path, pendingSelectionPath));

    private static bool SamePath(string? left, string? right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}

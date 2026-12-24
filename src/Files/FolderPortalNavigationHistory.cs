namespace DesktopOrganizer;

/// <summary>每入口、仅运行时的成功访问记录；请求失败或取消时不调用 RecordSuccess。</summary>
internal sealed class FolderPortalNavigationHistory
{
    internal const int MaximumVisits = 50;
    internal sealed class Visit(string relativePath)
    {
        public string RelativePath { get; } = relativePath;
        public PortalDirectoryEntry? SelectedEntry { get; set; }

        public string? RestoreSelection(PortalReadResult result) =>
            SelectedEntry is { } selected && SamePath(result.CurrentRelativePath, RelativePath)
                ? result.Entries.FirstOrDefault(selected.IsSameItem)?.FullPath : null;
    }

    private readonly List<Visit> _visits = [];
    private int _current = -1;

    public Visit? GetTarget(int direction)
    {
        int index = _current + direction;
        return direction is -1 or 1 && index >= 0 && index < _visits.Count
            ? _visits[index]
            : null;
    }

    public void RememberSelection(string relativePath, PortalDirectoryEntry? selected)
    {
        if (_current >= 0 && SamePath(_visits[_current].RelativePath, relativePath))
            _visits[_current].SelectedEntry = selected;
    }

    public string? RecallSelection(PortalReadResult? result) =>
        _current >= 0 && result != null ? _visits[_current].RestoreSelection(result) : null;

    public void RecordSuccess(string relativePath, Visit? target = null)
    {
        // 使用访问对象而非路径定位：同一目录可在不同时间多次出现在历史中。
        if (target != null && SamePath(target.RelativePath, relativePath) &&
            _visits.IndexOf(target) is int targetIndex && targetIndex >= 0)
        {
            _current = targetIndex;
            return;
        }
        if (_current >= 0 && SamePath(_visits[_current].RelativePath, relativePath))
            return; // F5、监听补读或重试当前目录，不影响前进分支。

        _visits.RemoveRange(_current + 1, _visits.Count - _current - 1);
        _visits.Add(new Visit(relativePath));
        if (_visits.Count > MaximumVisits) _visits.RemoveAt(0);
        _current = _visits.Count - 1;
    }

    private static bool SamePath(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}

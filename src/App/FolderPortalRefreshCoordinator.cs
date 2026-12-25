namespace DesktopOrganizer;

/// <summary>在界面线程协调入口状态、读取和目录监听。工作区之间可以复用 ID，不能复用读取结果。</summary>
internal sealed class FolderPortalRefreshCoordinator(FolderPortalWatcherCoordinator watchers)
{
    private readonly Dictionary<string, FolderPortalRuntimeState> _states = new(StringComparer.OrdinalIgnoreCase);

    public bool IsListFocused => _states.Values.Any(state => state.CurrentList?.IsKeyboardFocusWithin == true);

    // 按 ID 只能定位已挂载的视图。读取、命令和监听通知必须通过 Find 核对配置所有者。
    public FolderPortalRuntimeState? MountedState(string id) => _states.GetValueOrDefault(id);

    public FolderPortalRuntimeState? Find(FolderPortalInfo portal) =>
        MountedState(portal.Id) is { } state && state.Matches(portal) ? state : null;

    public FolderPortalRuntimeState PrepareRead(FolderPortalInfo portal)
    {
        // 手动刷新可能早于视觉重建。新根和同 ID 新实例都不能复用旧缓存或历史。
        if (Find(portal) is not { } state)
        {
            if (_states.ContainsKey(portal.Id)) Remove(portal.Id);
            state = new FolderPortalRuntimeState(portal);
            _states.Add(portal.Id, state);
        }
        watchers.CancelPending(portal.Id);
        return state;
    }

    public readonly record struct Completion(bool PathChanged, bool RefreshAgain);

    public Completion? ApplyRead(FolderPortalInfo portal, FolderPortalRuntimeState state,
        FolderPortalNavigationHistory.Visit? historyTarget, PortalReadResult result,
        bool refreshPending, bool allowWatching)
    {
        if (!ReferenceEquals(Find(portal), state)) return null;

        bool changed = state.ApplyRead(result, historyTarget);
        if (!result.Success)
        {
            watchers.CancelPending(portal.Id);
            return new Completion(false, false);
        }

        if (!allowWatching) return new Completion(changed, false);
        // 同路径错误恢复也会更换监听。重绑期间的变化与读取期间的通知合并成一次补读。
        bool rebound = watchers.TryBind(portal.Id, result.CurrentPath, out bool bindingChanged) && bindingChanged;
        return new Completion(changed, refreshPending || rebound);
    }

    public bool ConsumeNotification(FolderPortalInfo portal, long version) =>
        watchers.IsCurrentNotification(portal.Id, version) &&
        Find(portal) is { } state && !state.Reads.DeferRefresh();

    public void StopWatching()
    {
        watchers.UnbindAll();
        foreach (var state in _states.Values) state.Reads.ClearRefresh();
    }

    // 恢复监听后需补齐暂停期间的变化。已有读取时推迟到该请求成功完成。
    public bool ResumeWatching(FolderPortalInfo portal)
    {
        if (Find(portal) is not { } state) return true;
        if (state.LastSuccessfulResult is { } result)
            watchers.TryBind(portal.Id, result.CurrentPath);
        return !state.Reads.DeferRefresh();
    }

    public void DetachView(string id)
    {
        if (MountedState(id) is not { } state) return;
        state.CancelCommand();
        state.View = null;
        state.Navigation = null;
    }

    public void Remove(string id)
    {
        DetachView(id);
        if (_states.Remove(id, out var state)) state.Reads.Cancel();
        watchers.Unbind(id);
    }

    public void Clear()
    {
        watchers.UnbindAll();
        foreach (var state in _states.Values) state.Cancel();
        _states.Clear();
    }
}

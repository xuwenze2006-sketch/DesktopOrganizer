namespace DesktopOrganizer;

public partial class MainWindow
{
    // 只跨越当前文件队列。名称随确认的改名迁移，入队时间和身份防止同名新项目继承资格。
    private readonly Dictionary<string, InboxItemInfo> _deferredNewItems = new(StringComparer.OrdinalIgnoreCase);
    private bool _retryDesktopAutomation;

    private void ResetDeferredAutomation()
    {
        _deferredNewItems.Clear();
        _retryDesktopAutomation = false;
    }

    private bool ApplyDesktopAutomation(IReadOnlySet<string> newItems, bool hadBaseline)
    {
        if (_isSafeModeActive)
        {
            ResetDeferredAutomation();
            return false;
        }

        var inbox = _appLayout.InboxItems;
        if (!IsAutoClassificationActive || !hadBaseline)
        {
            _deferredNewItems.Clear();
        }
        else
        {
            foreach (var (name, prior) in _deferredNewItems.ToArray())
                if (!inbox.TryGetValue(name, out var entry) || entry.DetectedUtc != prior.DetectedUtc ||
                    !InboxQueueManager.IdentitiesMatch(entry.Identity, prior.Identity))
                    _deferredNewItems.Remove(name);
            foreach (string name in newItems)
                if (inbox.TryGetValue(name, out var entry) && entry.ReviewState == InboxReviewState.Pending)
                    _deferredNewItems[name] = entry.Copy();
        }

        // 仍接纳文件身份、标签和收件箱扫描。最后一个文件操作释放后按最新状态补算规则。
        if (HasPendingFileOperations)
        {
            _retryDesktopAutomation = _deferredNewItems.Count != 0 ||
                _appLayout.UserRules.Any(rule => rule.Lifecycle == UserRuleLifecycle.Enabled);
            return false;
        }

        var candidates = _deferredNewItems.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        ResetDeferredAutomation();
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool changed = ApplyEnabledRulesCore(claimed);
        candidates.ExceptWith(claimed);
        if (candidates.Count == 0) return changed;

        // 自动处理只接受刚到达的项目。用户显式“接受全部”仍审阅整个列表。
        var plans = InboxQueueManager.PlanAutomaticAcceptances(
            inbox, _appLayout.ItemIdentities, _appLayout.Groups, paused: false, candidates);
        return ApplyInboxAcceptancePlans(plans, explicitReview: false) > 0 || changed;
    }
}

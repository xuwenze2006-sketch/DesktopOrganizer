namespace DesktopOrganizer;

public partial class MainWindow
{
    // 仅记录动作会影响的归属。标签是追加动作，无须阻止同期的手工归组或标签编辑。
    private RuleReviewContext CaptureRuleReview(UserOrganizationRuleInfo rule, OrganizationRuleExecutionPlan plan)
    {
        var target = rule.ActionKind == OrganizationRuleActionKind.AddToVirtualGroup
            ? _appLayout.Groups.FirstOrDefault(g => string.Equals(g.UserRuleId, rule.Id, StringComparison.OrdinalIgnoreCase))
            : null;
        List<RulePlacementReview> placements = [];
        if (rule.ActionKind != OrganizationRuleActionKind.AddTag && plan.Actions.Count > 0)
        {
            var owners = new Dictionary<string, GroupInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in _appLayout.Groups)
                foreach (string name in group.ItemNames) owners.TryAdd(name, group);
            foreach (var action in plan.Actions)
            {
                owners.TryGetValue(action.DisplayName, out var owner);
                _appLayout.InboxItems.TryGetValue(action.DisplayName, out var inbox);
                placements.Add(new(owner?.Id, owner?.UserRuleId, owner?.AutoCategoryKey,
                    inbox?.ReviewState, inbox?.DetectedUtc));
            }
        }
        return new(CaptureRuleEditor(rule), _appLayout.ActiveWorkspaceId, _desktopPaths?.Revision,
            target?.Id, target?.Name, placements);
    }

    internal bool CanReviewUserRule(out string error)
    {
        error = _isClosing ? "程序正在退出，未执行规则。"
            : !CanChangeWorkspaceLayout(out _) ? "请等文件任务、自动分类和拖动结束后重新预览规则。"
            : _desktopScanUnavailable || (_desktopPaths != null && !IsCurrentDesktop(_desktopPaths))
                ? "桌面状态已变化，请刷新后重新预览规则。"
            : string.Empty;
        return error.Length == 0;
    }

    internal bool ConfirmReviewedRule(UserRulePreviewView preview, out string error) =>
        TryReviewCurrentPlan(preview.RuleId, preview, out _, out error) &&
        ConfirmUserRulePreview(preview.RuleId, out error);

    private bool TryReviewCurrentPlan(string id, UserRulePreviewView preview,
        out OrganizationRuleExecutionPlan plan, out string error)
    {
        plan = preview.ExecutionPlan;
        if (!CanReviewUserRule(out error) ||
            !TryBuildUserRulePreview(id, out var current, out error) || current == null)
            return false;

        var before = preview.Review;
        var after = current.Review;
        if (before.Definition != after.Definition || before.DesktopRevision != after.DesktopRevision ||
            before.WorkspaceId != after.WorkspaceId || before.TargetId != after.TargetId ||
            before.TargetName != after.TargetName || !RulePlansEquivalent(plan, current.ExecutionPlan) ||
            !before.Placements.SequenceEqual(after.Placements) || !RulePreviewIdentitiesEquivalent(preview, current))
        {
            error = "规则、工作区或待处理项目已变化，请重新预览。本次没有修改。";
            return false;
        }
        plan = current.ExecutionPlan;
        return true;
    }

    // 监听有延迟，界面已接纳的快照可能仍指向被替换的原件。在后台只读取计划中的文件身份。
    internal async Task<bool> VerifyReviewedRuleFilesAsync(UserRulePreviewView preview)
    {
        var token = _lifetimeCts.Token;
        try
        {
            return await Task.Run(() =>
            {
                var paths = _desktopPathResolver.Refresh();
                if (!paths.IsAvailable || paths.Revision != preview.Review.DesktopRevision) return false;
                foreach (var action in preview.ExecutionPlan.Actions)
                {
                    token.ThrowIfCancellationRequested();
                    if (!preview.ExpectedItemIdentities.TryGetValue(action.DisplayName, out var expected)) return false;
                    if (expected.Kind == DesktopItemKind.ShellNamespace) continue;
                    string path = action.Location;
                    if (!IsDesktopChild(paths, path) || !PathsEqual(expected.LastKnownPath, path)) return false;
                    // 用户桌面的同名文件优先于公共桌面，即使公共桌面的原件仍在原位置。
                    string userPath = Path.Combine(paths.UserDesktop.Path!, action.DisplayName);
                    if (!PathsEqual(path, userPath) && Path.Exists(userPath)) return false;

                    var current = DesktopItemIdentityReader.ReadFile(path, out var attributes);
                    if (!attributes.HasValue || !RuleItemIdentityMatches(expected, current)) return false;
                    if (preview.Review.Definition.ModifiedWithinDays.HasValue &&
                        current.LastWriteTimeUtcTicks != expected.LastWriteTimeUtcTicks) return false;
                    if (preview.Review.Definition.RequireTopLevelProjectMarker)
                    {
                        var classification = DesktopCategoryClassifier.ClassifyWithReliability(path, attributes);
                        if (!classification.IsReliable || classification.Category.Key != "development-projects")
                            return false;
                    }
                }
                return true;
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Security.SecurityException)
        {
            _diagnostics.Log($"RULE failed to verify preview: {error.Message}");
            return false;
        }
    }

    private static bool RuleItemIdentityMatches(DesktopItemIdentityInfo left, DesktopItemIdentityInfo right) =>
        string.IsNullOrWhiteSpace(left.FileId) == string.IsNullOrWhiteSpace(right.FileId) &&
        left.CreationTimeUtcTicks == right.CreationTimeUtcTicks &&
        InboxQueueManager.IdentitiesMatch(left, right);
}

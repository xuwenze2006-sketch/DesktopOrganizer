namespace DesktopOrganizer;

public partial class DesktopSearchWindow
{
    private readonly Action<DesktopSearchKeyboardAction, DesktopSearchResult, bool?> _runShellAction;
    private CancellationTokenSource? _verification;
    private bool _closed;
    private bool _refreshingDesktop;
    internal Task PendingSearchAction { get; private set; } = Task.CompletedTask;

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshFromDesktopAsync();

    internal async Task RefreshFromDesktopAsync()
    {
        if (_closed || _isCalculatorMode || _refreshingDesktop) return;
        CancelSearchAction();
        _refreshingDesktop = true;
        if (RefreshButton.IsKeyboardFocusWithin) QueryBox.Focus();
        RefreshButton.IsEnabled = false;
        RefreshButton.Content = "刷新中…";
        ClearActionFeedback();
        UpdateResultActionAvailability();
        try
        {
            bool refreshed = await _mainWindow.RefreshForSearchAsync();
            if (_closed || _isCalculatorMode) return;
            if (refreshed) RefreshResultsCore(preserveViewport: true);
            else ShowActionProblem("桌面暂时无法完整读取。已保留搜索条件，请稍后再刷新。");
        }
        finally
        {
            _refreshingDesktop = false;
            if (!_closed)
            {
                RefreshButton.IsEnabled = true;
                RefreshButton.Content = "刷新";
                UpdateResultActionAvailability();
            }
        }
    }

    private void ShowActionProblem(string? problem)
    {
        ClearActionFeedback();
        LocateFeedbackText.Text = problem;
        LocateFeedbackCard.Visibility = Visibility.Visible;
    }

    // 查询、筛选、翻页、重新选择以及关闭窗口都撤回未完成的请求，即使用户随后又选回原行。
    private void CancelSearchAction()
    {
        var source = _verification;
        _verification = null;
        source?.Cancel();
    }

    private bool TryExecuteSelectedAction(DesktopSearchKeyboardAction action)
    {
        if (_closed || _isCalculatorMode || _isRefreshingResults || Selected is not { } selected ||
            action == DesktopSearchKeyboardAction.None ||
            (action == DesktopSearchKeyboardAction.CopyPath && !CanCopyPath(selected.Result.Location)))
            return false;
        if (!_refreshingDesktop && _verification == null)
            PendingSearchAction = ExecuteSearchActionAsync(action, selected);
        return true;
    }

    private async Task ExecuteSearchActionAsync(DesktopSearchKeyboardAction action, SearchListItem selected)
    {
        ClearActionFeedback();
        if (_mainWindow.SearchActionProblem(selected.Target, selected.Result, CurrentRequest()) is { } problem)
        {
            ShowActionProblem(problem);
            return;
        }

        var clipboard = action == DesktopSearchKeyboardAction.CopyPath ? _mainWindow.BeginTextCopy() : default;
        // 实际扫描到的文件再读一次身份，避免监听通知尚未送达时打开同名替换件。
        if (selected.Target is { Revision: not null, Identity.Kind: DesktopItemKind.FileSystem })
        {
            using var source = new CancellationTokenSource();
            _verification = source;
            UpdateResultActionAvailability();
            CopyFeedbackText.Text = "正在核对所选项目…";
            CopyFeedbackText.Visibility = Visibility.Visible;
            bool verified;
            try
            {
                verified = await _mainWindow.VerifySearchFileAsync(selected.Target, source.Token);
            }
            finally
            {
                if (ReferenceEquals(_verification, source))
                {
                    _verification = null;
                    ClearActionFeedback();
                    UpdateResultActionAvailability();
                }
            }
            if (_closed || source.IsCancellationRequested || !ReferenceEquals(Selected, selected)) return;
            if (!verified)
            {
                ShowActionProblem("所选文件已变化或暂时无法读取。请刷新后重新选择。");
                return;
            }
            if (_mainWindow.SearchActionProblem(selected.Target, selected.Result, CurrentRequest()) is { } changed)
            {
                ShowActionProblem(changed);
                return;
            }
        }

        switch (action)
        {
            case DesktopSearchKeyboardAction.Locate:
                if (!_mainWindow.LocateDesktopSearchResult(selected.DisplayName, out string? failure))
                {
                    ShowActionProblem(failure);
                    return;
                }
                break;
            case DesktopSearchKeyboardAction.Open:
            case DesktopSearchKeyboardAction.Reveal:
                _runShellAction(action, selected.Result, selected.Target.Identity?.IsDirectory);
                break;
            case DesktopSearchKeyboardAction.CopyPath:
                if (!_mainWindow.CanCompleteTextCopy(clipboard))
                {
                    ShowActionProblem("剪贴板已有新内容，本次没有覆盖。");
                    return;
                }
                try
                {
                    _writeClipboardText(selected.Result.Location);
                    CopyFeedbackText.Text = "已复制完整路径，可粘贴到其他程序。";
                }
                catch (ExternalException)
                {
                    CopyFeedbackText.Text = "暂时无法复制路径，剪贴板可能正被占用，请稍后重试。";
                }
                CopyFeedbackText.Visibility = Visibility.Visible;
                break;
        }
        if (ShouldCloseAfterAction(action)) Close();
    }
}

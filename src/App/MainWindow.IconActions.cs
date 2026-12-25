namespace DesktopOrganizer;

public partial class MainWindow
{
    private (FileSelection Target, GroupInfo? Group)? _firstIconPress;
    private long _iconActionVersion;
    internal Task PendingIconAction { get; private set; } = Task.CompletedTask;

    // 双击期间可能换行、换组或替换同名文件。沿用第一次按下时的目标。
    internal bool HandleIconOpenGesture(FrameworkElement element, int clickCount,
        Action<string, bool, bool>? openTarget = null)
    {
        if (element.Tag is not IconTag tag) return false;
        if (clickCount != 2)
        {
            _iconActionVersion++;
            _firstIconPress = (CaptureSingleFile(tag.DisplayName), tag.Group);
            return false;
        }

        ClearPendingIconDrag();
        var first = _firstIconPress;
        _firstIconPress = null;
        if (first == null || !ReferenceEquals(first.Value.Group, tag.Group) ||
            first.Value.Target.Items[0].Name != tag.DisplayName ||
            !PathsEqual(first.Value.Target.Items[0].Path, tag.FullPath))
        {
            StatusText.Text = SelectionChangedMessage;
            return true;
        }
        PendingIconAction = RunIconActionAsync(first.Value.Target, false,
            () => _allIconVisuals.TryGetValue(tag.DisplayName, out var current) && ReferenceEquals(current, element),
            openTarget, checkSelection: false);
        return true;
    }

    private async Task RunIconActionAsync(FileSelection target, bool reveal, Func<bool>? isCurrent,
        Action<string, bool, bool>? openTarget, bool checkSelection = true)
    {
        long version = ++_iconActionVersion;
        string? Problem() => isCurrent?.Invoke() == false ? SelectionChangedMessage :
            ValidateReviewedSelection(target, checkSelection, single: true, allowRename: false, out _);
        if (Problem() is { } error)
        {
            StatusText.Text = error;
            return;
        }
        var item = target.Items[0];
        if (item.Identity?.Kind == DesktopItemKind.FileSystem)
        {
            bool verified = await VerifySelectionFilesAsync(target);
            if (_isClosing || version != _iconActionVersion) return;
            if (!verified || Problem() != null)
            {
                StatusText.Text = "文件或选区已变化，未打开项目。请刷新后重试。";
                return;
            }
        }
        bool directory = item.Identity?.IsDirectory == true;
        if (openTarget != null) openTarget(item.Path, reveal, directory);
        else if (reveal) RevealInExplorer(item.Path, directory);
        else OpenDesktopItem(item.Path);
    }
}

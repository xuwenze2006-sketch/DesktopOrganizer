namespace DesktopOrganizer;

public partial class MainWindow
{
    private enum TagChange { Replace, Add, Remove }

    private void EditTagsFromMenu(object owner, string name, string path, TagChange change,
        Func<SimpleInputDialog, bool?>? confirm)
    {
        // “编辑此项”只操作右键命中的项目，另一项正在移动不影响它。
        if (TakeIconMenuTarget(owner, name, path, single: change == TagChange.Replace) is { } selection)
            EditTags(selection, change, confirm);
    }

    internal void EditDesktopItemTags(string displayName, Func<SimpleInputDialog, bool?>? confirm = null)
    {
        EditTags(CaptureSingleFile(displayName), TagChange.Replace, confirm);
    }

    internal void EditSelectedItemTags(bool remove, Func<SimpleInputDialog, bool?>? confirm = null) =>
        EditTags(CaptureFileSelection(includeIdentity: true), remove ? TagChange.Remove : TagChange.Add, confirm);

    private void EditTags(FileSelection selection, TagChange change, Func<SimpleInputDialog, bool?>? confirm)
    {
        bool single = change == TagChange.Replace;
        if (!single && selection.Items.Length < 2)
        {
            StatusText.Text = "请先选择至少两个桌面项目";
            return;
        }
        var first = selection.Items[0];
        bool checkSelection = !single || _selectedItemNames.Contains(first.Name);
        if (ValidateReviewedSelection(selection, checkSelection, single, allowRename: false, out _) is { } error)
        {
            StatusText.Text = error;
            return;
        }

        string OriginalTags(string name) => ItemTagPolicy.FormatEditorText(_appLayout.ItemTags.GetValueOrDefault(name));
        string original = single ? OriginalTags(first.Name) : string.Empty;
        int count = selection.Items.Length;
        var (title, prompt) = change switch
        {
            TagChange.Replace => ($"编辑本地标签 · {first.Name}", "留空清除全部标签。"),
            TagChange.Add => ("批量添加本地标签", $"为所选 {count} 项添加标签。"),
            _ => ("批量移除本地标签", $"从所选 {count} 项移除标签。")
        };
        var dialog = CreateInputDialog(prompt + "用逗号或分号分隔。\n" +
            "含分隔符的标签用英文双引号包围，内部双引号写成两个。\n" +
            "普通引号按字面保留，标签内部可含空格。", original);
        dialog.Title = title;
        dialog.Width = 480;
        dialog.AllowEmpty = single;
        dialog.ConfigureValidation(text => ItemTagPolicy.TryParseEditorText(text, out _, out _),
            "请输入有效标签，含分隔符时请补全英文双引号，内部双引号写成两个。");

        // 在关闭对话框前报告冲突，保留可复制、可重试的草稿。关闭回调也可能带来一次刷新。
        string? Review(string text, out List<string> tags, out string currentName)
        {
            currentName = first.Name;
            if (!ItemTagPolicy.TryParseEditorText(text, out tags, out string message)) return message;
            if (!single && tags.Count == 0) return "请至少输入一个要添加或移除的标签。";
            var problem = ValidateReviewedSelection(selection, checkSelection, single, allowRename: single, out currentName);
            if (problem != null) return problem;
            return single && original != OriginalTags(currentName)
                ? "已保存的标签已变化，请复制草稿后重新打开，核对最新标签。"
                : null;
        }

        if (selection.Revision != null)
        {
            dialog.ConfigureVerification(async (text, token) =>
            {
                if (Review(text, out _, out string name) is { } error) return error;
                // 只对已经由扫描确认的单项改名使用新路径。后台不读取可变选区或布局。
                var targets = single ? CaptureSingleFile(name) : selection;
                bool verified = await VerifySelectionFilesAsync(targets, token);
                if (!verified) return "项目已变化或无法读取，请复制草稿，刷新后再试。";
                return single && !_desktopItems.ContainsKey(name) ? "项目已改名，请核对后重新确认。" : null;
            });
        }
        dialog.ConfigureSubmission(text => Review(text, out _, out _) switch
        {
            SelectionChangedMessage => "选区、工作区或项目已变化，请复制草稿后重新选择项目。",
            var problem => problem
        });
        if ((confirm == null ? dialog.ShowDialog() : confirm(dialog)) != true) return;
        if (Review(dialog.ResultText, out var tags, out string name) is { } failure)
        {
            StatusText.Text = failure;
            return;
        }

        if (single)
        {
            bool changed = ItemTagPolicy.SetTags(_appLayout.ItemTags, name, tags);
            if (changed) SaveLayout();
            StatusText.Text = !changed ? $"“{name}”的本地标签未变化"
                : tags.Count == 0 ? $"已清除“{name}”的本地标签"
                : $"已保存“{name}”的本地标签：{string.Join("、", tags)}";
            return;
        }

        // 批量只增删本次指定的标签，保留同时新增的其他标签。所有目标通过校验才开始修改。
        bool remove = change == TagChange.Remove;
        int changedCount = 0;
        foreach (var item in selection.Items)
        {
            bool changed = remove
                ? ItemTagPolicy.RemoveTags(_appLayout.ItemTags, item.Name, tags)
                : ItemTagPolicy.AddTags(_appLayout.ItemTags, item.Name, tags);
            if (changed) changedCount++;
        }
        if (changedCount > 0) SaveLayout();
        string formatted = string.Join("、", tags);
        StatusText.Text = changedCount == 0
            ? remove ? $"所选 {count} 项都不包含标签：{formatted}" : $"所选 {count} 项都已包含标签：{formatted}"
            : remove ? $"已从所选项目移除标签：{formatted}，实际更新 {changedCount}/{count} 项"
                : $"已为所选项目添加标签：{formatted}，实际更新 {changedCount}/{count} 项";
    }
}

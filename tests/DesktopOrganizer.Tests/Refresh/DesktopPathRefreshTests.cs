using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed partial class DesktopPathRefreshTests
{
    [STATestMethod]
    public void Scan_UserDesktopWinsBothDisplayedNameAndPath()
    {
        using var fixture = new Fixture();
        string userPath = Path.Combine(fixture.UserA, "Report.TXT");
        File.WriteAllText(userPath, "user");
        File.WriteAllText(Path.Combine(fixture.Common, "report.txt"), "public");
        var scan = fixture.Scan();

        Assert.IsTrue(scan.PhysicalScanComplete);
        Assert.AreEqual(userPath, scan.Items["report.txt"]);
        Assert.AreEqual("Report.TXT", scan.Items.Keys.Single());
    }

    [STATestMethod]
    public void Scan_CancellationDuringPathLookupStopsEvenWithEmptyDesktops()
    {
        using var source = new CancellationTokenSource();
        using var fixture = new Fixture(beforePathRead: source.Cancel);
        var error = Assert.ThrowsExactly<OperationCanceledException>(() =>
            DesktopScanSnapshot.Read(fixture.Resolver, source.Token));
        Assert.AreEqual(source.Token, error.CancellationToken);
    }

    [STATestMethod]
    public void IconType_LabelAndTooltipUseTheAcceptedFolderType()
    {
        using var fixture = new Fixture();
        const string name = "folder.lnk";
        string path = Directory.CreateDirectory(Path.Combine(fixture.UserA, name)).FullName;
        fixture.Refresh();
        Directory.Delete(path);
        // 固定图标缓存，避免本用例触发后台 Shell 图标提取。
        fixture.Field<Dictionary<string, BitmapSource?>>("_iconCache")["folder:" + path] = null;
        fixture.Field<Dictionary<string, System.Windows.FrameworkElement>>("_physicalFolderDropTargets").Clear();

        Border tile = fixture.CreateIcon(path, name);

        var content = (StackPanel)tile.Child;
        var label = (TextBlock)((Border)content.Children[1]).Child;
        Assert.AreEqual(name, label.Text, "快照中的文件夹即使以 .lnk 结尾，也不应裁剪名称。");
        ToolTip hint = IconToolTipTests.OpenHint(tile);
        Assert.IsTrue(IconToolTipTests.Lines(hint).Any(line => line.Text.Contains("真实文件夹")));
        Assert.IsFalse(fixture.Field<Dictionary<string, System.Windows.FrameworkElement>>("_physicalFolderDropTargets")
            .ContainsKey(path), "真实文件操作的目标登记仍需确认目录存在。");
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void IconType_ReusesAcceptedScanUntilTheNextSnapshot(bool initiallyFolder)
    {
        using var fixture = new Fixture();
        string path = Path.Combine(fixture.UserA, "subject.txt");
        if (initiallyFolder) Directory.CreateDirectory(path);
        else File.WriteAllText(path, "before");
        fixture.Refresh();
        string beforeKey = initiallyFolder ? "folder:" + path : "ext:.txt";
        string afterKey = initiallyFolder ? "ext:.txt" : "folder:" + path;
        Assert.AreEqual(beforeKey, fixture.IconCacheKey(path));

        if (initiallyFolder)
        {
            Directory.Delete(path);
            File.WriteAllText(path, "after");
        }
        else
        {
            File.Delete(path);
            Directory.CreateDirectory(path);
        }
        // 后台扫描本身不发布状态；UI 接受快照前使用此前读取成功的类型。
        fixture.Scan();
        Assert.AreEqual(beforeKey, fixture.IconCacheKey(path));
        fixture.Refresh();
        Assert.AreEqual(afterKey, fixture.IconCacheKey(path));
    }

    [STATestMethod]
    public void IconType_IncompleteScanKeepsTheLastAcceptedTypes()
    {
        using var fixture = new Fixture();
        string path = Directory.CreateDirectory(Path.Combine(fixture.UserA, "subject.txt")).FullName;
        fixture.Refresh();
        Directory.Delete(path);
        File.WriteAllText(path, "replacement");
        fixture.CommonPath = Path.Combine(fixture.Root, "unavailable");

        fixture.Refresh();

        Assert.IsTrue(fixture.Field<bool>("_desktopScanUnavailable"));
        Assert.AreEqual("folder:" + path, fixture.IconCacheKey(path));
        fixture.CommonPath = fixture.Common;
        fixture.Refresh();
        Assert.AreEqual("ext:.txt", fixture.IconCacheKey(path));
    }

    [STATestMethod]
    public void IconType_UnchangedScanReplacesRuntimeTypesBeforeReturning()
    {
        using var fixture = new Fixture();
        string path = Path.Combine(fixture.UserA, "subject.txt");
        File.WriteAllText(path, "file");
        fixture.Refresh();
        fixture.Field<DesktopItemTypeLookup>("_desktopItemTypes").ReplaceSnapshot(
            new Dictionary<string, bool> { [path] = true });
        Assert.AreEqual("folder:" + path, fixture.IconCacheKey(path));

        fixture.Refresh();

        Assert.AreEqual("ext:.txt", fixture.IconCacheKey(path));
    }

    [STATestMethod]
    public void IconType_DesktopMigrationDropsOldPathAndIgnoresSameNameIdentity()
    {
        using var fixture = new Fixture();
        string oldPath = Directory.CreateDirectory(Path.Combine(fixture.UserA, "subject.txt")).FullName;
        fixture.Refresh();
        string newPath = Path.Combine(fixture.UserB, "subject.txt");
        File.WriteAllText(newPath, "new file");
        // 新路径没有已接受的类型，不能根据旧路径的同名持久化身份判断为文件夹。
        Assert.AreEqual("file-system-file", fixture.VisualKind(newPath));
        fixture.UserPath = fixture.UserB;
        fixture.Refresh();
        Directory.Delete(oldPath);

        Assert.AreEqual("ext:.txt", fixture.IconCacheKey(newPath));
        Assert.AreEqual("ext:.txt", fixture.IconCacheKey(oldPath));
        Assert.AreEqual("missing", fixture.VisualKind(oldPath));
    }

    [STATestMethod]
    [DataRow("file")]
    [DataRow("folder")]
    [DataRow("missing")]
    public void IconType_OnlySuccessfulAttributeReadsProduceKnownTypes(string kind)
    {
        using var fixture = new Fixture();
        string path = Path.Combine(fixture.UserA, "subject.txt");
        if (kind == "file") File.WriteAllText(path, "file");
        else if (kind == "folder") Directory.CreateDirectory(path);
        DesktopItemIdentityReader.ReadFile(path, out FileAttributes? attributes);

        if (kind == "missing") Assert.IsNull(attributes);
        else Assert.AreEqual(File.GetAttributes(path), attributes);
    }

    [STATestMethod]
    public void Scan_ReReadsMigratedDesktopAndMergesTheCommonDesktop()
    {
        using var fixture = new Fixture();
        File.WriteAllText(Path.Combine(fixture.UserA, "old.txt"), "old");
        File.WriteAllText(Path.Combine(fixture.UserB, "new.txt"), "new");
        File.WriteAllText(Path.Combine(fixture.Common, "public.txt"), "public");

        DesktopScanSnapshot before = fixture.Scan();
        Assert.IsTrue(before.PhysicalScanComplete);
        CollectionAssert.AreEquivalent(new[] { "old.txt", "public.txt" }, before.Items.Keys.ToArray());
        fixture.UserPath = fixture.UserB;
        DesktopScanSnapshot after = fixture.Scan();

        Assert.IsTrue(after.PhysicalScanComplete);
        CollectionAssert.AreEquivalent(new[] { "new.txt", "public.txt" }, after.Items.Keys.ToArray());
        Assert.AreEqual(Path.Combine(fixture.UserB, "new.txt"), after.Items["new.txt"]);
        Assert.IsTrue(after.Paths.Revision > before.Paths.Revision);
    }

    [STATestMethod]
    public void Scan_EmptyUserPathCannotProduceACompleteSnapshot()
    {
        using var fixture = new Fixture();
        File.WriteAllText(Path.Combine(fixture.Common, "public.txt"), "public");
        fixture.UserPath = string.Empty;

        DesktopScanSnapshot scan = fixture.Scan();

        Assert.IsFalse(scan.PhysicalScanComplete);
        Assert.IsFalse(scan.Paths.UserDesktop.IsAvailable);
        Assert.IsNull(scan.Paths.UserDesktop.Path);
        Assert.IsEmpty(scan.Items, "用户路径未确定时，不用公共桌面的部分项目替代完整快照。");
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Rebuild_BeforeFirstCompleteSnapshotPreservesSavedLayout(bool firstScanFailed)
    {
        using var fixture = new Fixture();
        fixture.SeedLayout();
        string before = fixture.LayoutPositionsAndGroups();
        if (firstScanFailed)
        {
            fixture.UserPath = string.Empty;
            fixture.Refresh();
            Assert.IsTrue(fixture.Field<bool>("_desktopScanUnavailable"));
        }
        Assert.IsFalse(fixture.Field<bool>("_desktopSnapshotInitialized"));

        fixture.Rebuild();

        Assert.AreEqual(before, fixture.LayoutPositionsAndGroups(),
            "尚无完整快照时，缺失扫描结果不能作为清理已有布局的依据。");
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Refresh_UnavailableCommonDesktopKeepsCompleteLayoutUntilRecovery(bool pathIsEmpty)
    {
        using var fixture = new Fixture();
        fixture.WriteLayoutItems();
        File.WriteAllText(Path.Combine(fixture.Common, "public.txt"), "public");
        fixture.SeedLayout();
        fixture.Refresh();
        Assert.IsTrue(fixture.Field<bool>("_desktopSnapshotInitialized"));
        string before = fixture.LayoutPositionsAndGroups();
        string[] knownNames = fixture.Items.Keys.ToArray();

        fixture.CommonPath = pathIsEmpty ? string.Empty : Path.Combine(fixture.Root, "missing-common");
        fixture.Refresh();

        Assert.IsTrue(fixture.Field<bool>("_desktopScanUnavailable"));
        Assert.AreEqual(before, fixture.LayoutPositionsAndGroups());
        CollectionAssert.AreEquivalent(knownNames, fixture.Items.Keys.ToArray());

        fixture.CommonPath = fixture.Common;
        File.WriteAllText(Path.Combine(fixture.Common, "recovered.txt"), "recovered");
        fixture.Refresh();

        Assert.IsFalse(fixture.Field<bool>("_desktopScanUnavailable"));
        Assert.IsTrue(fixture.Items.ContainsKey("public.txt"));
        Assert.IsTrue(fixture.Items.ContainsKey("recovered.txt"));
        CollectionAssert.AreEqual(new[] { "grouped.txt" }, fixture.Layout.Groups.Single().ItemNames);
    }

    [STATestMethod]
    public void ClearClassification_BeforeFirstCompleteSnapshotPreservesGroupsAndOriginalPositions()
    {
        using var fixture = new Fixture();
        fixture.SeedLayout();
        fixture.Layout.Groups.Single().IsAutoCategory = true;
        string before = fixture.LayoutPositionsAndGroups();
        fixture.ClearClassification();
        Assert.AreEqual(before, fixture.LayoutPositionsAndGroups());
        StringAssert.Contains(fixture.Window.StatusText.Text, "尚未完整读取");
    }

    [STATestMethod]
    public void Refresh_ExistingEmptyDirectoriesRemoveOnlyTrulyMissingLayoutItems()
    {
        using var fixture = new Fixture();
        fixture.WriteLayoutItems();
        fixture.SeedLayout();
        fixture.Refresh();
        Assert.HasCount(2, fixture.Items);

        File.Delete(Path.Combine(fixture.UserA, "grouped.txt"));
        File.Delete(Path.Combine(fixture.UserA, "free.txt"));
        fixture.Refresh();

        Assert.IsTrue(fixture.Field<bool>("_desktopSnapshotInitialized"));
        Assert.IsFalse(fixture.Field<bool>("_desktopScanUnavailable"));
        Assert.IsEmpty(fixture.Items);
        Assert.IsEmpty(fixture.Layout.Groups.Single().ItemNames);
        Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey("free.txt"));
        Assert.IsFalse(fixture.Layout.AutoClassificationOriginalPositions.ContainsKey("grouped.txt"));
        Assert.IsTrue(Directory.Exists(fixture.UserA));
        Assert.IsTrue(Directory.Exists(fixture.Common));
    }

    [STATestMethod]
    public void ApplyDesktopPaths_ReusesWatchersThenMigratesDeduplicatesAndRejectsOldRevision()
    {
        using var fixture = new Fixture(safeMode: false);
        DesktopPathSnapshot first = fixture.Resolver.Refresh();
        Assert.IsTrue(fixture.Apply(first));
        FileSystemWatcher[] originalWatchers = fixture.Watchers.ToArray();
        Assert.HasCount(2, originalWatchers);

        Assert.IsTrue(fixture.Apply(fixture.Resolver.Refresh()));
        CollectionAssert.AreEqual(originalWatchers, fixture.Watchers.ToArray(),
            "位置和监听状态不变时不能反复重建监听器。");

        fixture.UserPath = fixture.UserB;
        fixture.CommonPath = fixture.UserB;
        DesktopPathSnapshot migrated = fixture.Resolver.Refresh();
        Assert.IsTrue(fixture.Apply(migrated));
        FileSystemWatcher replacement = fixture.Watchers.Single();
        Assert.AreEqual(fixture.UserB, replacement.Path);
        Assert.IsFalse(originalWatchers.Contains(replacement));
        CollectionAssert.AreEqual(new[] { fixture.UserB }, fixture.WatcherPaths());

        Assert.IsFalse(fixture.Apply(first), "迟到的旧结果不能把监听器迁回旧桌面。");
        Assert.AreSame(replacement, fixture.Watchers.Single());
        Assert.AreSame(migrated, fixture.Field<DesktopPathSnapshot>("_desktopPaths"));
    }

    [STATestMethod]
    public void BackgroundProbe_DetectsMigrationAndNewWatcherRefreshesTheNewDesktop()
    {
        using var fixture = new Fixture(safeMode: false);
        File.WriteAllText(Path.Combine(fixture.UserA, "old.txt"), "old");
        File.WriteAllText(Path.Combine(fixture.UserB, "new.txt"), "new");
        fixture.Refresh();
        Assert.IsTrue(fixture.Items.ContainsKey("old.txt"));

        fixture.UserPath = fixture.UserB;
        fixture.Probe();
        fixture.WaitForItem("new.txt");
        Assert.IsFalse(fixture.Items.ContainsKey("old.txt"));
        var tip = (ToolTip)fixture.Window.StatusText.ToolTip;
        var content = (StackPanel)tip.Content;
        StringAssert.Contains(string.Join("\n", content.Children.OfType<TextBlock>().Select(block => block.Text)), fixture.UserB);

        File.WriteAllText(Path.Combine(fixture.UserB, "watcher.txt"), "event");
        fixture.WaitForItem("watcher.txt");
        Assert.AreEqual(Path.Combine(fixture.UserB, "watcher.txt"), fixture.Items["watcher.txt"]);
    }

    [STATestMethod]
    [DataRow("unchanged")]
    [DataRow("renamed")]
    [DataRow("replaced")]
    public void IconTagEditor_SavesOnlyToTheOriginalProject(string change)
    {
        using var fixture = new Fixture();
        fixture.Refresh();
        const string name = "tagged.txt";
        string path = Path.Combine(fixture.UserA, name);
        File.WriteAllText(path, "original");
        fixture.Refresh();
        ItemTagPolicy.SetTags(fixture.Layout.ItemTags, name, ["原标签"]);
        string? beforeConfirmation = null;
        // 使用桌面宿主的无 owner 对话框分支；不创建或显示真实窗口。
        fixture.Set("_isAttachedToDesktop", true);

        fixture.Window.EditDesktopItemTags(name, dialog =>
        {
            fixture.Set("_isAttachedToDesktop", false);
            if (change == "renamed") File.Move(path, Path.Combine(fixture.UserA, "renamed.txt"));
            if (change == "replaced")
            {
                File.Move(path, Path.Combine(fixture.Root, "original.txt"));
                File.WriteAllText(path, "replacement");
            }
            fixture.Refresh();
            beforeConfirmation = JsonSerializer.Serialize(fixture.Layout);
            typeof(SimpleInputDialog).GetProperty(nameof(SimpleInputDialog.ResultText))!
                .SetValue(dialog, "新标签");
            return true;
        });

        if (change == "replaced")
        {
            Assert.AreEqual(beforeConfirmation, JsonSerializer.Serialize(fixture.Layout),
                "原文件被替换时不能把旧编辑内容写给同名新文件。");
            StringAssert.Contains(fixture.Window.StatusText.Text, "已变化");
            Assert.AreEqual("original", File.ReadAllText(Path.Combine(fixture.Root, "original.txt")));
            Assert.AreEqual("replacement", File.ReadAllText(path));
        }
        else
        {
            string currentName = change == "renamed" ? "renamed.txt" : name;
            CollectionAssert.AreEqual(new[] { "新标签" }, fixture.Layout.ItemTags[currentName],
                "改名后确认的标签仍应属于原文件。");
            if (change == "renamed") Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey(name));
            Assert.AreEqual("original", File.ReadAllText(Path.Combine(fixture.UserA, currentName)));
        }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void InboxTagEditor_RejectsReplacementWithoutDiscardingDraft(bool replace)
    {
        using var fixture = new Fixture();
        fixture.Refresh();
        const string name = "tagged.txt";
        string path = Path.Combine(fixture.UserA, name);
        File.WriteAllText(path, "original");
        fixture.Refresh();
        ItemTagPolicy.SetTags(fixture.Layout.ItemTags, name, ["原标签"]);
        var inbox = new InboxWindow(fixture.Window);
        object selected = inbox.InboxList.SelectedItem;
        inbox.TagEditorBox.Text = "未保存草稿";
        string? originalId = fixture.Layout.ItemIdentities[name].FileId;
        if (replace)
        {
            File.Move(path, Path.Combine(fixture.Root, "original.txt"));
            File.WriteAllText(path, "replacement");
            fixture.Refresh();
            Assert.IsFalse(string.IsNullOrWhiteSpace(originalId));
            Assert.AreNotEqual(originalId, fixture.Layout.ItemIdentities[name].FileId);
        }
        string before = JsonSerializer.Serialize(fixture.Layout);

        inbox.SaveTagsButton.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));

        if (replace)
        {
            Assert.AreEqual(before, JsonSerializer.Serialize(fixture.Layout),
                "旧列表项目的草稿不能写给已替换的同名新文件。");
            Assert.AreSame(selected, inbox.InboxList.SelectedItem);
            StringAssert.Contains(inbox.StatusText.Text, "已变化");
        }
        else CollectionAssert.AreEqual(new[] { "未保存草稿" }, fixture.Layout.ItemTags[name]);
        Assert.AreEqual("未保存草稿", inbox.TagEditorBox.Text);
        Assert.IsTrue(fixture.Layout.InboxItems.ContainsKey(name));
        Assert.AreEqual(replace ? "replacement" : "original", File.ReadAllText(path));
    }

    [STATestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void InboxAcceptance_ReplacesRuleAssignmentButProtectsManualAssignment(bool acceptAll, bool manuallyAssigned)
    {
        using var fixture = new Fixture();
        fixture.Refresh();
        const string name = "rule.txt";
        string path = Path.Combine(fixture.UserA, name);
        File.WriteAllText(path, "keep real file");
        fixture.Refresh();
        InboxItemInfo suggestion = fixture.Layout.InboxItems[name];
        Assert.AreEqual(ClassificationReliability.Reliable, suggestion.Reliability);
        string categoryKey = suggestion.SuggestedCategoryKey;

        var editor = new UserRuleEditorData(null, "文档规则", ".txt", string.Empty,
            UserRuleItemKindFilter.File, null, null, false,
            OrganizationRuleActionKind.AddToVirtualGroup, "规则分组");
        Assert.IsTrue(fixture.Window.TrySaveUserRule(editor, out string ruleId, out string error), error);
        Assert.IsTrue(fixture.Window.TryBuildUserRulePreview(ruleId, out UserRulePreviewView? preview, out error), error);
        Assert.IsNotNull(preview);
        Assert.AreEqual(1, preview.MatchCount);
        Assert.IsTrue(fixture.Window.ConfirmUserRulePreview(ruleId, out error), error);
        Assert.IsTrue(fixture.Window.TryExecuteUserRuleOnce(ruleId, preview, out error), error);
        GroupInfo ruleGroup = fixture.Layout.Groups.Single(group => group.UserRuleId == ruleId);
        CollectionAssert.AreEqual(new[] { name }, ruleGroup.ItemNames);
        Assert.AreEqual(UserRuleLifecycle.TrialApplied, fixture.Layout.UserRules.Single().Lifecycle);
        Assert.IsTrue(fixture.Layout.InboxItems.ContainsKey(name));
        if (manuallyAssigned) ruleGroup.ManuallyAssignedItemNames.Add(name);
        string before = JsonSerializer.Serialize(fixture.Layout);

        bool accepted = acceptAll
            ? fixture.Window.TryAcceptPendingReliableInboxSuggestions(out string message)
            : fixture.Window.TryAcceptInboxSuggestion(name, fixture.Layout.ItemIdentities[name], out message);

        Assert.AreEqual(!manuallyAssigned, accepted, message);
        Assert.AreEqual("keep real file", File.ReadAllText(path));
        Assert.AreEqual(manuallyAssigned, fixture.Layout.InboxItems.ContainsKey(name));
        GroupInfo owner = fixture.Layout.Groups.Single(group =>
            group.ItemNames.Contains(name, StringComparer.OrdinalIgnoreCase));
        if (manuallyAssigned)
        {
            Assert.AreSame(ruleGroup, owner);
            Assert.AreEqual(before, JsonSerializer.Serialize(fixture.Layout), "手工保护不能消费队列或改变布局。");
        }
        else
        {
            Assert.IsTrue(owner.IsAutoCategory, "接受成功后应实际进入建议分类，不能被旧规则归属夺回。");
            Assert.AreEqual(categoryKey, owner.AutoCategoryKey);
            Assert.IsEmpty(ruleGroup.ItemNames);
            Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey(name));
        }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AutoClassification_ConfirmedPreviewDoesNotDiscardChangesDuringConfirmation(bool waitForWatcher)
    {
        using var fixture = new Fixture(safeMode: !waitForWatcher);
        File.WriteAllText(Path.Combine(fixture.UserA, "before.txt"), "before");
        fixture.Refresh();
        string? acceptedLayout = null;

        fixture.Classify(message =>
        {
            StringAssert.Contains(message, "1 个可分类项目");
            File.WriteAllText(Path.Combine(fixture.UserA, "during-preview.txt"), "new");
            if (waitForWatcher)
            {
                fixture.WaitForItem("during-preview.txt");
                acceptedLayout = fixture.LayoutPositionsAndGroups();
            }
            return System.Windows.MessageBoxResult.Yes;
        });
        fixture.WaitForRefreshIdle();

        Assert.IsTrue(fixture.Items.ContainsKey("during-preview.txt"), "确认旧预览不能丢弃后来接受或读取到的文件。");
        Assert.IsTrue(fixture.Field<Dictionary<string, System.Windows.FrameworkElement>>("_freeIconVisuals")
            .ContainsKey("during-preview.txt"));
        if (acceptedLayout != null) Assert.AreEqual(acceptedLayout, fixture.LayoutPositionsAndGroups());
        Assert.IsFalse(fixture.Layout.Groups.Any(group => group.IsAutoCategory), "内容变化后应重新预览再分类。");
        StringAssert.Contains(fixture.Window.StatusText.Text, "重新预览");
        Assert.IsTrue(fixture.Window.AutoClassifyButton.IsEnabled);
        Assert.IsFalse(fixture.Field<bool>("_autoClassifyInProgress"));
    }

    [STATestMethod]
    public void AutoClassification_UnchangedConfirmationAppliesAndProtectsManualGroups()
    {
        using var fixture = new Fixture();
        fixture.WriteLayoutItems();
        fixture.SeedLayout();
        fixture.Refresh();
        GroupInfo manual = fixture.Layout.Groups.Single();

        fixture.Classify(_ => System.Windows.MessageBoxResult.Yes);

        Assert.AreSame(manual, fixture.Layout.Groups.Single(group => !group.IsAutoCategory));
        CollectionAssert.AreEqual(new[] { "grouped.txt" }, manual.ItemNames);
        CollectionAssert.AreEqual(new[] { "free.txt" }, fixture.Layout.Groups.Single(group => group.IsAutoCategory).ItemNames);
        Assert.AreEqual("grouped", File.ReadAllText(Path.Combine(fixture.UserA, "grouped.txt")));
        Assert.AreEqual("free", File.ReadAllText(Path.Combine(fixture.UserA, "free.txt")));
        Assert.IsTrue(fixture.Window.AutoClassifyButton.IsEnabled);
        Assert.IsFalse(fixture.Field<bool>("_autoClassifyInProgress"));
    }

    [STATestMethod]
    public void AutoClassification_CanceledPreviewKeepsLayoutAndReleasesCommand()
    {
        using var fixture = new Fixture();
        fixture.WriteLayoutItems();
        fixture.SeedLayout();
        fixture.Refresh();
        string before = fixture.LayoutPositionsAndGroups();

        fixture.Classify(_ => System.Windows.MessageBoxResult.No);

        Assert.AreEqual(before, fixture.LayoutPositionsAndGroups());
        Assert.AreEqual("已取消自动分类", fixture.Window.StatusText.Text);
        Assert.IsTrue(fixture.Window.AutoClassifyButton.IsEnabled);
        Assert.IsFalse(fixture.Field<bool>("_autoClassifyInProgress"));
    }

    [STATestMethod]
    public void AutoClassification_UnavailableConfirmationScanKeepsAcceptedLayoutAndReleasesCommand()
    {
        using var fixture = new Fixture();
        fixture.WriteLayoutItems();
        fixture.SeedLayout();
        fixture.Refresh();
        string before = fixture.LayoutPositionsAndGroups();

        fixture.Classify(_ =>
        {
            fixture.CommonPath = Path.Combine(fixture.Root, "missing-common");
            return System.Windows.MessageBoxResult.Yes;
        });

        Assert.AreEqual(before, fixture.LayoutPositionsAndGroups());
        Assert.IsTrue(fixture.Field<bool>("_desktopScanUnavailable"));
        Assert.IsTrue(fixture.Window.AutoClassifyButton.IsEnabled);
        Assert.IsFalse(fixture.Field<bool>("_autoClassifyInProgress"));
    }

    [STATestMethod]
    public void AutoClassification_InteractionStartedAfterPreviewKeepsLayoutAndReleasesCommand()
    {
        using var fixture = new Fixture();
        fixture.WriteLayoutItems();
        fixture.SeedLayout();
        fixture.Refresh();
        string before = fixture.LayoutPositionsAndGroups();

        fixture.Classify(_ =>
        {
            fixture.Set("_isControlPanelDragging", true);
            return System.Windows.MessageBoxResult.Yes;
        });

        Assert.AreEqual(before, fixture.LayoutPositionsAndGroups());
        StringAssert.Contains(fixture.Window.StatusText.Text, "结束当前拖动");
        Assert.IsTrue(fixture.Window.AutoClassifyButton.IsEnabled);
        Assert.IsFalse(fixture.Field<bool>("_autoClassifyInProgress"));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Scan_SupersededPathsDiscardSuccessAndFailureBeforeRetrying(bool oldPathUnavailable)
    {
        using var fixture = new Fixture();
        File.WriteAllText(Path.Combine(fixture.UserA, "old.txt"), "old");
        File.WriteAllText(Path.Combine(fixture.UserB, "current.txt"), "current");
        if (oldPathUnavailable) fixture.CommonPath = string.Empty;

        var recorder = RequestScanBeforeUiCallback(fixture);
        fixture.UserPath = fixture.UserB;
        fixture.CommonPath = fixture.Common;
        fixture.Resolver.Refresh();
        fixture.WaitForRefreshIdle();

        CollectionAssert.AreEqual(new[] { "current.txt" }, fixture.Items.Keys.ToArray());
        Assert.AreEqual(2, recorder.Samples.Count(sample => sample.Stage == "scan"));
        Assert.AreEqual(1, recorder.Samples.Count(sample => sample.Stage == "compare"),
            "只有当前路径的结果可以进入快照比较。");
        Assert.IsFalse(fixture.Field<bool>("_desktopScanUnavailable"));
        Assert.AreEqual(0, fixture.Field<int>("_consecutiveIncompleteScans"));
        Assert.IsFalse(fixture.HasPendingRefresh);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Scan_ClosingOrCancellationBeforeCallbackDiscardsFailure(bool closing)
    {
        using var fixture = new Fixture();
        fixture.WriteLayoutItems();
        fixture.SeedLayout();
        fixture.Refresh();
        DesktopPathSnapshot acceptedPaths = fixture.Field<DesktopPathSnapshot>("_desktopPaths");
        string before = fixture.LayoutPositionsAndGroups();
        fixture.CommonPath = string.Empty;

        var recorder = RequestScanBeforeUiCallback(fixture);
        if (closing) fixture.Set("_isClosing", true);
        else fixture.Invoke("CancelActiveDesktopRefresh");
        fixture.WaitForRefreshIdle();

        Assert.AreSame(acceptedPaths, fixture.Field<DesktopPathSnapshot>("_desktopPaths"));
        Assert.AreEqual(before, fixture.LayoutPositionsAndGroups());
        Assert.IsFalse(fixture.Field<bool>("_desktopScanUnavailable"));
        Assert.AreEqual(0, fixture.Field<int>("_consecutiveIncompleteScans"));
        Assert.IsFalse(recorder.Completed);
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void AutoClassification_DoesNotApplyWhileFileTasksCanChangeIdentities(bool pendingAtStart)
    {
        using var fixture = new Fixture();
        fixture.WriteLayoutItems();
        fixture.SeedLayout();
        fixture.Refresh();
        string before = fixture.LayoutPositionsAndGroups();
        int prompts = 0;
        if (pendingAtStart) fixture.Set("_fileOperationCount", 1);
        fixture.Classify(_ =>
        {
            prompts++;
            fixture.Set("_fileOperationCount", 1);
            return System.Windows.MessageBoxResult.Yes;
        });
        Assert.AreEqual(pendingAtStart ? 0 : 1, prompts);
        Assert.AreEqual(before, fixture.LayoutPositionsAndGroups());
        StringAssert.Contains(fixture.Window.StatusText.Text, "文件任务");
        Assert.IsFalse(fixture.Field<bool>("_autoClassifyInProgress"));
    }

    [STATestMethod]
    public void AutoClassification_PathChangedAndReturnedDuringConfirmationRequiresNewPreview()
    {
        using var fixture = new Fixture();
        fixture.WriteLayoutItems();
        fixture.SeedLayout();
        fixture.Refresh();
        string before = fixture.LayoutPositionsAndGroups();

        fixture.Classify(_ =>
        {
            fixture.UserPath = fixture.UserB;
            fixture.Resolver.Refresh();
            fixture.UserPath = fixture.UserA;
            return System.Windows.MessageBoxResult.Yes;
        });
        fixture.WaitForRefreshIdle();

        Assert.AreEqual(before, fixture.LayoutPositionsAndGroups());
        StringAssert.Contains(fixture.Window.StatusText.Text, "重新预览");
        Assert.IsTrue(fixture.Window.AutoClassifyButton.IsEnabled);
        Assert.IsFalse(fixture.Field<bool>("_autoClassifyInProgress"));
    }

    private static DesktopRefreshPerformanceRecorder RequestScanBeforeUiCallback(Fixture fixture)
    {
        var recorder = new DesktopRefreshPerformanceRecorder();
        fixture.Window.RefreshPerformanceRecorder = recorder;
        fixture.Invoke("RequestDesktopRefresh", false, null);
        Assert.IsTrue(SpinWait.SpinUntil(() => recorder.Samples.Any(sample => sample.Stage == "scan"),
            TimeSpan.FromSeconds(8)), "先等后台枚举完成，此时尚未处理快照的 UI 回调。");
        return recorder;
    }

    [STATestMethod]
    [DataRow("startup")]
    [DataRow("migration")]
    [DataRow("rebind")]
    public void Scan_BindingWatchersRecoversChangesAfterEnumerationExactlyOnce(string scenario)
    {
        using var fixture = new Fixture(safeMode: false);
        if (scenario != "startup")
        {
            fixture.Refresh();
            fixture.Invoke("CancelScheduledDesktopRefresh");
            if (scenario == "migration")
                fixture.UserPath = fixture.UserB;
            else
                fixture.Invoke("StopDesktopWatchers");
        }

        var recorder = RequestScanBeforeUiCallback(fixture);
        Assert.IsFalse(fixture.Watchers.Any(watcher => watcher.Path == fixture.UserPath));
        string missed = Path.Combine(fixture.UserPath, "during-bind.txt");
        File.WriteAllText(missed, "created before monitoring");

        fixture.WaitForWatcherRecovery();

        Assert.IsTrue(fixture.Items.TryGetValue("during-bind.txt", out string? accepted),
            "健康监听的后续路径巡检不会再次读取目录，必须在首次绑定时补读。");
        Assert.AreEqual(missed, accepted);
        Assert.HasCount(2, fixture.Watchers);
        Assert.AreEqual(2, recorder.Samples.Count(sample => sample.Stage == "scan"));
        Assert.IsFalse(fixture.HasPendingRefresh);
    }

    [STATestMethod]
    public void Scan_UnchangedHealthyWatchersDoNotScheduleAnotherRead()
    {
        using var fixture = new Fixture(safeMode: false);
        fixture.Refresh();
        fixture.Invoke("CancelScheduledDesktopRefresh");
        var watchers = fixture.Watchers.ToArray();

        fixture.Refresh();

        CollectionAssert.AreEqual(watchers, fixture.Watchers.ToArray());
        Assert.IsFalse(fixture.HasPendingRefresh);
    }

    [STATestMethod]
    public void ApplyDesktopPaths_DirectoryGoneBeforeBindingKeepsOtherWatcherAndRecoversOnProbe()
    {
        using var fixture = new Fixture(safeMode: false);
        DesktopPathSnapshot available = fixture.Resolver.Refresh();
        Directory.Delete(fixture.UserA);

        Assert.IsTrue(fixture.Apply(available));
        Assert.AreEqual(fixture.Common, fixture.Watchers.Single().Path);
        Assert.IsFalse(fixture.HasPendingRefresh, "监听未完整建立时不能触发反复补读。");

        Directory.CreateDirectory(fixture.UserA);
        File.WriteAllText(Path.Combine(fixture.UserA, "recovered.txt"), "available again");
        fixture.Probe();
        fixture.WaitForRefreshIdle();

        Assert.HasCount(2, fixture.Watchers);
        Assert.IsTrue(fixture.Items.ContainsKey("recovered.txt"));
        Assert.IsFalse(fixture.HasPendingRefresh, "路径巡检主动补读后不应再启动延时扫描。");
    }

    [STATestMethod]
    public void BackgroundProbe_RebindsFailedWatcherAndRecoversChangesWithoutAPathRevision()
    {
        using var fixture = new Fixture(safeMode: false);
        RequestScanBeforeUiCallback(fixture);
        string missedPath = Path.Combine(fixture.UserA, "before-monitoring.txt");
        File.WriteAllText(missedPath, "created after enumeration");
        // 真实目录占用让监听启动失败，不伪造监听列表或路径可用性。
        using (var directoryLock = (Microsoft.Win32.SafeHandles.SafeFileHandle)typeof(NativeMethods)
            .GetMethod("CreateFileW", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null,
                [fixture.UserA, 1u, 0u, IntPtr.Zero, 3u, 0x02000000u, IntPtr.Zero])!)
        {
            Assert.IsFalse(directoryLock.IsInvalid);
            Assert.IsTrue(Directory.Exists(fixture.UserA));
            fixture.WaitForRefreshIdle();
            Assert.IsTrue(fixture.Field<bool>("_desktopSnapshotInitialized"));
            Assert.IsFalse(fixture.Field<bool>("_desktopScanUnavailable"));
            CollectionAssert.AreEqual(new[] { fixture.Common }, fixture.Watchers.Select(w => w.Path).ToArray());
            Assert.IsFalse(fixture.HasPendingWatcherRestart);
            Assert.IsFalse(fixture.Window.HasPendingScanRetry);
            Assert.IsFalse(fixture.Items.ContainsKey("before-monitoring.txt"));
        }
        long revision = fixture.Resolver.Current.Revision;

        fixture.Probe();
        fixture.WaitForRefreshIdle();

        Assert.AreEqual(revision, fixture.Resolver.Current.Revision, "目录位置和可用性没有变化。");
        Assert.HasCount(2, fixture.Watchers);
        Assert.IsTrue(fixture.Items.ContainsKey("before-monitoring.txt"), "补建监听后必须读取此前错过的变化。");
        Assert.IsTrue(fixture.Field<Dictionary<string, System.Windows.FrameworkElement>>("_freeIconVisuals")
            .ContainsKey("before-monitoring.txt"));
        File.WriteAllText(Path.Combine(fixture.UserA, "after-rebind.txt"), "new watcher event");
        fixture.WaitForItem("after-rebind.txt");
    }

    [STATestMethod]
    public void BackgroundProbe_HealthyUnchangedWatchersDoNotScanOrRebind()
    {
        using var fixture = new Fixture(safeMode: false);
        fixture.Refresh();
        fixture.WaitForWatcherRecovery();
        FileSystemWatcher[] watchers = fixture.Watchers.ToArray();
        var recorder = new DesktopRefreshPerformanceRecorder();
        fixture.Window.RefreshPerformanceRecorder = recorder;

        fixture.Probe();
        fixture.WaitForRefreshIdle();

        CollectionAssert.AreEqual(watchers, fixture.Watchers.ToArray());
        Assert.IsEmpty(recorder.Samples, "健康监听的相同路径巡检不能额外扫描桌面。");
    }

    [STATestMethod]
    public void WatcherError_RecoversChangesBetweenScanAndRebindingThenReceivesNewEvents()
    {
        using var fixture = new Fixture(safeMode: false);
        fixture.Refresh();
        fixture.Invoke("CancelScheduledDesktopRefresh");
        FileSystemWatcher previousWatcher = fixture.Watchers.Single(watcher => watcher.Path == fixture.UserA);
        foreach (FileSystemWatcher watcher in fixture.Watchers) watcher.EnableRaisingEvents = false;
        var recorder = new DesktopRefreshPerformanceRecorder();
        fixture.Window.RefreshPerformanceRecorder = recorder;
        // Windows 的非取消监听错误会先停用事件，再通知应用错误。
        fixture.Invoke("DesktopWatcher_Error", previousWatcher,
            new ErrorEventArgs(new System.ComponentModel.Win32Exception(5)));
        // 只让 Dispatcher 消费监听通知，扫描启动后立即停止泵送，保留回填前的盲区。
        var frame = new DispatcherFrame();
        var timeout = Stopwatch.StartNew();
        void StopAtScan(object? sender, EventArgs args)
        {
            if (fixture.Window.IsDesktopRefreshRunning || timeout.Elapsed >= TimeSpan.FromSeconds(8))
                frame.Continue = false;
        }
        var timer = new DispatcherTimer(DispatcherPriority.Background, fixture.Window.Dispatcher)
            { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += StopAtScan;
        fixture.Window.Dispatcher.Hooks.OperationCompleted += StopAtScan;
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally
        {
            timer.Stop();
            fixture.Window.Dispatcher.Hooks.OperationCompleted -= StopAtScan;
        }
        Assert.IsTrue(SpinWait.SpinUntil(() => recorder.Samples.Any(sample => sample.Stage == "scan"),
            TimeSpan.FromSeconds(8)), "恢复扫描应已完成，UI 尚未开始重绑监听。");
        string gapPath = Path.Combine(fixture.UserA, "during-gap.txt");
        File.WriteAllText(gapPath, "created after enumeration, before monitoring resumed");
        Assert.IsFalse(previousWatcher.EnableRaisingEvents);
        Assert.IsFalse(fixture.Items.ContainsKey("during-gap.txt"));

        fixture.WaitForWatcherRecovery();

        Assert.IsTrue(fixture.Items.ContainsKey("during-gap.txt"), "监听恢复后必须补上盲区中的文件变化。");
        Assert.IsTrue(fixture.Field<Dictionary<string, System.Windows.FrameworkElement>>("_freeIconVisuals")
            .ContainsKey("during-gap.txt"));
        Assert.AreNotSame(previousWatcher, fixture.Watchers.Single(watcher => watcher.Path == fixture.UserA));
        File.WriteAllText(Path.Combine(fixture.UserA, "after-recovery.txt"), "new watcher event");
        fixture.WaitForItem("after-recovery.txt");
    }

    internal sealed class Fixture : IDisposable
    {
        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(8);
        private readonly ConcurrentQueue<string> _writes = new();
        private readonly List<Task> _refreshes = [];

        public string Root { get; }
        public string UserA { get; }
        public string UserB { get; }
        public string Common { get; }
        public string UserPath { get; set; }
        public string CommonPath { get; set; }
        public DesktopPathResolver Resolver { get; }
        public MainWindow Window { get; }
        public AppLayoutData Layout => Field<AppLayoutData>("_appLayout");
        public Dictionary<string, string> Items => Field<Dictionary<string, string>>("_desktopItems");
        public IReadOnlyList<FileSystemWatcher> Watchers => Field<DesktopWatcherSet>("_desktopWatchers").Snapshot;
        public bool HasPendingWatcherRestart => Field<DesktopWatcherSet>("_desktopWatchers").RestartPending;
        public bool HasPendingRefresh => Field<DesktopRefreshDebouncer>("_refreshDebouncer").IsPending;

        public Fixture(bool safeMode = true, ShellIconLoadService? iconLoadService = null,
            Action? beforePathRead = null)
        {
            Root = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", Guid.NewGuid().ToString("N"));
            UserA = Directory.CreateDirectory(Path.Combine(Root, "原用户桌面")).FullName;
            UserB = Directory.CreateDirectory(Path.Combine(Root, "迁移后桌面")).FullName;
            Common = Directory.CreateDirectory(Path.Combine(Root, "公共桌面")).FullName;
            UserPath = UserA;
            CommonPath = Common;
            Resolver = new DesktopPathResolver(folder =>
            {
                beforePathRead?.Invoke();
                return folder == Environment.SpecialFolder.DesktopDirectory ? UserPath : CommonPath;
            });
            // 不调用 Show/Loaded，不读用户布局，写入委托只接收内存快照。
            Window = new MainWindow(false, _writes.Enqueue, Resolver);
            if (iconLoadService != null)
            {
                Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
                Set("_shellIconLoadService", iconLoadService);
            }
            Set("_isSafeModeActive", safeMode);
            Layout.SnapToGrid = false;
            Layout.RecycleBinWidget.IsVisible = false;
            AppDiagnostics diagnostics = Field<AppDiagnostics>("_diagnostics");
            typeof(AppDiagnostics).GetField("_logDirectory", PrivateInstance)!.SetValue(diagnostics, Root);
            typeof(AppDiagnostics).GetField("_logPath", PrivateInstance)!
                .SetValue(diagnostics, Path.Combine(Root, "diagnostics.log"));
        }

        public T Field<T>(string name) =>
            (T)typeof(MainWindow).GetField(name, PrivateInstance)!.GetValue(Window)!;

        internal void Set(string name, object value) =>
            typeof(MainWindow).GetField(name, PrivateInstance)!.SetValue(Window, value);

        internal object? Invoke(string name, params object?[] arguments)
        {
            MethodInfo? method = typeof(MainWindow).GetMethod(name, PrivateInstance);
            Assert.IsNotNull(method, $"缺少运行入口 {name}");
            return method.Invoke(Window, arguments);
        }

        public void Synchronize()
        {
            var task = (Task)Invoke("CheckDesktopSynchronizationAsync")!;
            PumpUntil(() => task.IsCompleted, "基础同步巡检未结束。");
            task.GetAwaiter().GetResult();
            WaitForRefreshIdle();
        }

        public void WaitForRefreshIdle()
        {
            PumpUntil(() => !Window.IsDesktopRefreshRunning, "基础同步刷新尚未结束。");
        }

        public void WaitForWatcherRecovery() => PumpUntil(() =>
            !HasPendingWatcherRestart &&
            !HasPendingRefresh &&
            !Window.IsDesktopRefreshRunning,
            "监听恢复及其刷新尚未结束。");

        public DesktopScanSnapshot Scan() => DesktopScanSnapshot.Read(Resolver, CancellationToken.None);

        public void Refresh(bool clearIconCache = false)
        {
            var task = (Task)Invoke("RefreshDesktopSnapshotAsync", clearIconCache, null)!;
            _refreshes.Add(task);
            PumpUntil(() => task.IsCompleted, "桌面刷新未在预期时间内结束。");
            task.GetAwaiter().GetResult();
        }

        public void Classify(Func<string, System.Windows.MessageBoxResult> confirm)
        {
            SynchronizationContext? previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Window.Dispatcher));
            try
            {
                var task = (Task)Invoke("AutoClassifyDesktopAsync", confirm)!;
                _refreshes.Add(task);
                PumpUntil(() => task.IsCompleted, "自动分类命令未在预期时间内结束。");
                task.GetAwaiter().GetResult();
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
        }

        public void WaitForIcons() => PumpUntil(() =>
            Field<System.Collections.IDictionary>("_queuedIconLoads").Count == 0 &&
            Field<System.Collections.IDictionary>("_pendingIconVisuals").Count == 0,
            "图标排队或回填未完成。");

        public bool Apply(DesktopPathSnapshot snapshot) => (bool)Invoke("ApplyDesktopPaths", snapshot)!;

        public void Probe()
        {
            var task = (Task)Invoke("CheckDesktopPathChangesAsync")!;
            PumpUntil(() => task.IsCompleted, "后台桌面位置探测未结束。");
            task.GetAwaiter().GetResult();
        }

        public void WaitForItem(string name) => PumpUntil(() => Items.ContainsKey(name),
            $"新桌面项目 {name} 未通过自动刷新出现。");

        public string[] WatcherPaths() => (string[])Invoke("GetDesktopWatcherPaths")!;

        public void Rebuild() => Invoke("RebuildDesktopIconsCore", new HashSet<string>(), false);

        public string IconCacheKey(string path) => (string)typeof(MainWindow).GetMethod(
            "GetIconCacheKey", PrivateInstance | BindingFlags.Static)!.Invoke(Window, [path])!;

        public string VisualKind(string path) => (string)Invoke("GetDesktopItemVisualKind", path)!;

        public Border CreateIcon(string path, string name) => (Border)Invoke("CreateIconVisual", path, name, null)!;

        public void ClearClassification() => Invoke("ClearAutoClassificationAfterConfirmation",
            (object)Layout.Groups.ToArray());

        public void WriteLayoutItems()
        {
            File.WriteAllText(Path.Combine(UserA, "grouped.txt"), "grouped");
            File.WriteAllText(Path.Combine(UserA, "free.txt"), "free");
        }

        public void SeedLayout()
        {
            Layout.Groups.Add(new GroupInfo
            {
                Id = "saved-group", Name = "原有分组", ItemNames = ["grouped.txt"],
                X = 50, Y = 80, Width = 300, Height = 240, IsSizeLocked = true
            });
            Layout.FreeIcons["free.txt"] = new IconPosition { X = 420, Y = 360 };
            Layout.AutoClassificationOriginalPositions["grouped.txt"] = new IconPosition { X = 500, Y = 480 };
        }

        public string LayoutPositionsAndGroups() => JsonSerializer.Serialize(new
        {
            Layout.Groups,
            Layout.FreeIcons,
            Layout.AutoClassificationOriginalPositions
        });

        private void PumpUntil(Func<bool> completed, string error)
        {
            if (completed()) return;
            var elapsed = Stopwatch.StartNew();
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.Background, Window.Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(10)
            };
            timer.Tick += (_, _) =>
            {
                if (completed() || elapsed.Elapsed >= WaitTimeout) frame.Continue = false;
            };
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
            Assert.IsTrue(completed(), error);
        }

        public void Dispose()
        {
            Set("_isClosing", true);
            foreach (FieldInfo field in typeof(MainWindow).GetFields(PrivateInstance)
                         .Where(field => field.FieldType == typeof(DispatcherTimer)))
                ((DispatcherTimer)field.GetValue(Window)!).Stop();
            Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            Invoke("CancelScheduledDesktopRefresh");
            Invoke("CancelActiveDesktopRefresh");
            Invoke("StopDesktopWatchers");
            Field<RefreshCancellationEpoch>("_refreshCancellationEpoch").Dispose();
            Invoke("StopAsyncIconLoading");
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            PumpUntil(() => _refreshes.All(task => task.IsCompleted) &&
                !Window.IsDesktopRefreshRunning && Field<int>("_layoutWriterRunning") == 0 &&
                !Window.HasPendingScanRetry && Field<int>("_desktopPathCheckRunning") == 0 &&
                !HasPendingWatcherRestart,
                "fixture 后台任务尚未退出，不能删除测试目录。");
            Field<CancellationTokenSource>("_lifetimeCts").Dispose();
            Field<SemaphoreSlim>("_layoutWriteGate").Dispose();

            string testParent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests")) +
                Path.DirectorySeparatorChar;
            string target = Path.GetFullPath(Root);
            Assert.IsTrue(target.StartsWith(testParent, StringComparison.OrdinalIgnoreCase));
            Directory.Delete(target, recursive: true);
        }
    }
}

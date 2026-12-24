using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml.Linq;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class OperationCenterWindowTests
{
    [TestMethod]
    public void JournalGrid_CopiesCompleteRowsWithHeaders()
    {
        XDocument document = LoadOperationCenterXaml();
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        XElement grid = document.Descendants().Single(element =>
            string.Equals(
                (string?)element.Attribute(xaml + "Name"),
                "JournalGrid",
                StringComparison.Ordinal));

        Assert.AreEqual("Single", grid.Attribute("SelectionMode")?.Value);
        Assert.AreEqual("FullRow", grid.Attribute("SelectionUnit")?.Value);
        Assert.AreEqual("IncludeHeader", grid.Attribute("ClipboardCopyMode")?.Value);
        Assert.AreEqual(
            8,
            grid.Descendants().Count(element => element.Name.LocalName is
                "DataGridTemplateColumn" or "DataGridTextColumn"));
        AssertClipboardBinding(document, "时间", "{Binding TimeText}");
        AssertClipboardBinding(document, "项目", "{Binding ItemText}");
        AssertClipboardBinding(document, "来源", "{Binding SourceText}");
        AssertClipboardBinding(document, "目标", "{Binding TargetText}");
        AssertClipboardBinding(document, "撤销能力", "{Binding ReversibilityText}");
        AssertClipboardBinding(document, "错误 / 说明", "{Binding ErrorText}");
        AssertTextColumnBinding(document, "类型", "{Binding KindText}");
        AssertTextColumnBinding(document, "状态", "{Binding StateText}");
        Assert.IsTrue(document.Descendants().Any(element =>
            element.Name.LocalName == "TextBlock" &&
            ((string?)element.Attribute("Text"))?.Contains(
                "Ctrl+C",
                StringComparison.Ordinal) == true));
        Assert.IsTrue(document.Descendants().Any(element =>
            element.Name.LocalName == "TextBlock" &&
            ((string?)element.Attribute("Text"))?.Contains(
                "每秒自动刷新",
                StringComparison.Ordinal) == true));
        Assert.IsTrue(document.Descendants().Any(element =>
            element.Name.LocalName == "TextBlock" &&
            ((string?)element.Attribute("Text"))?.Contains(
                "默认按最近时间排序",
                StringComparison.Ordinal) == true));

        XElement copyButton = FindNamedElement(
            document,
            xaml,
            "CopySelectedDetailsButton");
        Assert.AreEqual(
            "{x:Static ApplicationCommands.Copy}",
            copyButton.Attribute("Command")?.Value);
        Assert.AreEqual(
            "{Binding ElementName=JournalGrid}",
            copyButton.Attribute("CommandTarget")?.Value);
        StringAssert.Contains(copyButton.Attribute("ToolTip")?.Value, "Ctrl+C");
    }

    [TestMethod]
    public void FindRestoredSelectionIndex_FollowsSameEntryAcrossRefresh()
    {
        Assert.AreEqual(
            1,
            OperationCenterWindow.FindRestoredSelectionIndex(
                ["new", "selected", "old"],
                "SELECTED"));
    }

    [TestMethod]
    public void FindRestoredSelectionIndex_DoesNotSelectReplacementOrFirstRow()
    {
        Assert.AreEqual(
            -1,
            OperationCenterWindow.FindRestoredSelectionIndex(
                ["new", "other"],
                "missing"));
        Assert.AreEqual(
            -1,
            OperationCenterWindow.FindRestoredSelectionIndex(
                ["new", "other"],
                null));
    }

    [STATestMethod]
    public void RefreshView_PreservesUserSortAndSelectedEntryIdentity()
    {
        DateTime now = DateTime.UtcNow;
        var journal = new FileOperationJournalData
        {
            Entries =
            [
                NewJournalEntry(
                    "recent",
                    now,
                    FileOperationJournalKind.MoveIntoFolder,
                    "recent.txt"),
                NewJournalEntry(
                    "selected",
                    now.AddMinutes(-1),
                    FileOperationJournalKind.EmptyRecycleBin,
                    "selected.txt")
            ]
        };
        var window = new OperationCenterWindow(() => journal, () => null);
        StopRefreshTimer(window);

        var sortDescription = new SortDescription(
            "KindText",
            ListSortDirection.Ascending);
        window.JournalGrid.Items.SortDescriptions.Add(sortDescription);
        object selectedRow = FindOperationRow(window, "selected");
        if (window.JournalGrid.Items.IndexOf(selectedRow) != 0)
        {
            window.JournalGrid.Items.SortDescriptions.Clear();
            sortDescription = new SortDescription(
                "KindText",
                ListSortDirection.Descending);
            window.JournalGrid.Items.SortDescriptions.Add(sortDescription);
        }

        DataGridColumn kindColumn = window.JournalGrid.Columns.Single(column =>
            string.Equals(column.Header as string, "类型", StringComparison.Ordinal));
        kindColumn.SortDirection = sortDescription.Direction;
        selectedRow = FindOperationRow(window, "selected");
        Assert.AreEqual(0, window.JournalGrid.Items.IndexOf(selectedRow));
        window.JournalGrid.SelectedItem = selectedRow;
        object originalItemsSource = window.JournalGrid.ItemsSource;

        InvokeRefreshView(window);

        Assert.AreSame(originalItemsSource, window.JournalGrid.ItemsSource);
        Assert.AreSame(selectedRow, window.JournalGrid.SelectedItem);
        Assert.AreEqual(1, window.JournalGrid.Items.SortDescriptions.Count);
        Assert.AreEqual(
            sortDescription.PropertyName,
            window.JournalGrid.Items.SortDescriptions[0].PropertyName);
        Assert.AreEqual(
            sortDescription.Direction,
            window.JournalGrid.Items.SortDescriptions[0].Direction);
        Assert.AreEqual(sortDescription.Direction, kindColumn.SortDirection);
        Assert.AreEqual("selected", GetOperationRowId(window.JournalGrid.Items[0]));
        Assert.AreEqual("selected", GetOperationRowId(window.JournalGrid.SelectedItem));
    }

    [STATestMethod]
    public void RefreshView_WhenSameEntryChanges_ReplacesRowsAndRestoresSelection()
    {
        DateTime now = DateTime.UtcNow;
        FileOperationJournalData journal = new()
        {
            Entries =
            [
                NewJournalEntry(
                    "changing",
                    now,
                    FileOperationJournalKind.MoveIntoFolder,
                    "changing.txt")
            ]
        };
        var window = new OperationCenterWindow(() => journal, () => null);
        StopRefreshTimer(window);
        window.JournalGrid.SelectedIndex = 0;
        object originalItemsSource = window.JournalGrid.ItemsSource;
        object originalSelection = window.JournalGrid.SelectedItem;
        FileOperationJournalEntry updated = NewJournalEntry(
            "changing",
            now,
            FileOperationJournalKind.MoveIntoFolder,
            "changing.txt");
        updated.State = FileOperationJournalState.Succeeded;
        updated.CompletedUtc = now.AddSeconds(2);
        updated.ErrorMessage = "状态已更新";
        journal = new FileOperationJournalData { Entries = [updated] };

        InvokeRefreshView(window);

        Assert.AreNotSame(originalItemsSource, window.JournalGrid.ItemsSource);
        Assert.AreNotSame(originalSelection, window.JournalGrid.SelectedItem);
        Assert.AreEqual("changing", GetOperationRowId(window.JournalGrid.SelectedItem));
        Assert.AreEqual(
            "已成功",
            GetOperationRowText(window.JournalGrid.SelectedItem, "StateText"));
        Assert.AreEqual(
            "状态已更新",
            GetOperationRowText(window.JournalGrid.SelectedItem, "ErrorText"));
    }

    [STATestMethod]
    public void RefreshView_WhenRowsStaySame_StillUpdatesProtectionWarning()
    {
        string? warning = null;
        var journal = new FileOperationJournalData
        {
            Entries =
            [
                NewJournalEntry(
                    "stable",
                    DateTime.UtcNow,
                    FileOperationJournalKind.MoveToRecycleBin,
                    "stable.txt")
            ]
        };
        var window = new OperationCenterWindow(() => journal, () => warning);
        StopRefreshTimer(window);
        object originalItemsSource = window.JournalGrid.ItemsSource;
        warning = "账本当前进入保护态";

        InvokeRefreshView(window);

        Assert.AreSame(originalItemsSource, window.JournalGrid.ItemsSource);
        Assert.AreEqual(Visibility.Visible, window.ProtectionWarningBorder.Visibility);
        Assert.AreEqual("账本当前进入保护态", window.ProtectionWarningText.Text);
    }

    [STATestMethod]
    public void RefreshView_WithTwentyOneSuccessfulMoves_OnlyMarksTwentyCurrentCandidates()
    {
        DateTime now = DateTime.UtcNow;
        var journal = new FileOperationJournalData
        {
            Entries = Enumerable.Range(0, 21)
                .Select(index => NewSucceededMove($"move-{index}", now.AddMinutes(index)))
                .ToList()
        };
        var window = new OperationCenterWindow(journal);
        StopRefreshTimer(window);

        Assert.AreEqual(21, window.JournalGrid.Items.Count);
        Assert.AreEqual("当前不在撤销候选中",
            GetOperationRowText(FindOperationRow(window, "move-0"), "ReversibilityText"));
        foreach (var entry in journal.Entries.Skip(1))
        {
            string text = GetOperationRowText(FindOperationRow(window, entry.Id), "ReversibilityText");
            StringAssert.Contains(text, entry.Id == "move-20" ? "下一项撤销" : "后续撤销候选");
        }
    }

    [STATestMethod]
    public void RefreshView_BusyAndProtectedKeepSelectionAndBlockNextMove()
    {
        var history = new FileMoveUndoHistory([NewSucceededMove("selected", DateTime.UtcNow)]);
        var availability = new FileMoveUndoAvailability(history, false, null);
        var window = new OperationCenterWindow(() => availability);
        StopRefreshTimer(window);
        window.JournalGrid.SelectedIndex = 0;
        foreach (var (busy, warning, expected) in new (bool, string?, string)[]
                 { (true, null, "正在处理"), (true, "故障", "保护"), (false, "故障", "保护"), (false, null, "下一项撤销") })
        {
            availability = new(history, busy, warning);
            InvokeRefreshView(window);
            Assert.AreEqual("selected", GetOperationRowId(window.JournalGrid.SelectedItem));
            StringAssert.Contains(GetOperationRowText(window.JournalGrid.SelectedItem, "ReversibilityText"), expected);
            Assert.AreEqual(!busy && warning == null, availability.CanUndo);
        }
    }

    [STATestMethod]
    public void RefreshView_RenameShowsChineseActionAndManualRenameOption()
    {
        var entry = NewJournalEntry("rename", DateTime.UtcNow, FileOperationJournalKind.Rename, "旧名.txt");
        entry.State = FileOperationJournalState.Succeeded;
        var journal = new FileOperationJournalData { Entries = [entry] };
        var window = new OperationCenterWindow(journal);
        StopRefreshTimer(window);

        object row = FindOperationRow(window, "rename");
        Assert.AreEqual("重命名", GetOperationRowText(row, "KindText"));
        Assert.AreEqual("可手动改回原名", GetOperationRowText(row, "ReversibilityText"));
    }

    [STATestMethod]
    public void RefreshView_WhenCandidateIsRemoved_UpdatesCapabilityAndKeepsSelection()
    {
        var journal = new FileOperationJournalData
        {
            Entries = [NewSucceededMove("selected", DateTime.UtcNow)]
        };
        var window = new OperationCenterWindow(journal);
        StopRefreshTimer(window);
        window.JournalGrid.SelectedIndex = 0;
        StringAssert.Contains(GetOperationRowText(window.JournalGrid.SelectedItem, "ReversibilityText"), "下一项撤销");

        var undo = NewUndo(journal.Entries.Single());
        undo.State = FileOperationJournalState.Failed;
        undo.ErrorCode = "DestinationChanged";
        journal.Entries.Add(undo);
        InvokeRefreshView(window);

        Assert.AreEqual("selected", GetOperationRowId(window.JournalGrid.SelectedItem));
        StringAssert.Contains(GetOperationRowText(window.JournalGrid.SelectedItem, "ReversibilityText"), "已被替换");
        Assert.AreEqual(FileOperationJournalState.Succeeded, journal.Entries[0].State);
    }

    [STATestMethod]
    [DataRow("identity")]
    [DataRow("path")]
    [DataRow("result")]
    [DataRow("reverse")]
    [DataRow("unverified")]
    public void RefreshView_ContradictoryUndoCannotClaimSuccess(string scenario)
    {
        var move = NewSucceededMove("original", DateTime.UtcNow);
        var undo = NewUndo(move);
        switch (scenario)
        {
            case "identity": undo.ExpectedIdentity = "unrelated"; break;
            case "path": undo.DestinationPath += ".different"; break;
            case "result": undo.ResultIdentity = "unrelated"; break;
            case "unverified": undo.State = FileOperationJournalState.Uncertain; break;
        }
        var journal = new FileOperationJournalData
        {
            Entries = scenario == "reverse" ? [undo, move] : [move, undo]
        };
        var window = new OperationCenterWindow(journal);
        StopRefreshTimer(window);

        StringAssert.Contains(
            GetOperationRowText(FindOperationRow(window, move.Id), "ReversibilityText"), "需人工核对");
        StringAssert.Contains(window.SummaryText.Text, "需人工核对 1");
    }

    private static FileOperationJournalEntry NewUndo(FileOperationJournalEntry move) => new()
    {
        Id = "undo", Kind = FileOperationJournalKind.UndoMove, State = FileOperationJournalState.Succeeded,
        DisplayName = move.DisplayName, SourcePath = move.DestinationPath, DestinationPath = move.SourcePath,
        ExpectedIdentity = move.ExpectedIdentity, UndoOfEntryId = move.Id, CompletedUtc = DateTime.UtcNow
    };

    [STATestMethod]
    public void RefreshView_WhenUndoSucceeded_OverridesRemainingCandidate()
    {
        var move = NewSucceededMove("original", DateTime.UtcNow);
        var undo = NewUndo(move);
        var journal = new FileOperationJournalData { Entries = [move, undo] };
        var window = new OperationCenterWindow(journal);
        StopRefreshTimer(window);

        Assert.AreEqual(
            "已成功撤销，不可再次撤销",
            GetOperationRowText(FindOperationRow(window, move.Id), "ReversibilityText"));
        Assert.AreEqual(
            "不可再次撤销",
            GetOperationRowText(FindOperationRow(window, undo.Id), "ReversibilityText"));
    }

    [TestMethod]
    [DataRow(true, true, true, true, true)]
    [DataRow(false, true, true, true, false)]
    [DataRow(true, false, true, true, false)]
    [DataRow(true, true, false, true, false)]
    [DataRow(true, true, true, false, false)]
    public void ShouldRestoreJournalGridFocus_RequiresFocusedRestoredRowAndLiveGrid(
        bool selectedRowHadKeyboardFocus,
        bool sameEntryRestored,
        bool windowIsVisible,
        bool gridIsEnabled,
        bool expected)
    {
        Assert.AreEqual(
            expected,
            OperationCenterWindow.ShouldRestoreJournalGridFocus(
                selectedRowHadKeyboardFocus,
                sameEntryRestored,
                windowIsVisible,
                gridIsEnabled));
    }

    private static void AssertClipboardBinding(
        XDocument document,
        string header,
        string expectedBinding)
    {
        XElement column = document.Descendants().Single(element =>
            element.Name.LocalName == "DataGridTemplateColumn" &&
            string.Equals(
                (string?)element.Attribute("Header"),
                header,
                StringComparison.Ordinal));
        Assert.AreEqual(
            expectedBinding,
            column.Attribute("ClipboardContentBinding")?.Value);
    }

    private static FileOperationJournalEntry NewJournalEntry(
        string id,
        DateTime requestedUtc,
        FileOperationJournalKind kind,
        string displayName) => new()
        {
            Id = id,
            BatchId = "operation-center-sort-test",
            RequestedUtc = requestedUtc,
            Kind = kind,
            DisplayName = displayName
        };

    private static FileOperationJournalEntry NewSucceededMove(string id, DateTime completedUtc)
    {
        FileOperationJournalEntry entry = NewJournalEntry(
            id, completedUtc, FileOperationJournalKind.MoveIntoFolder, $"{id}.txt");
        entry.SourcePath = $@"C:\Desktop\{entry.DisplayName}";
        entry.DestinationPath = $@"C:\Desktop\Target\{entry.DisplayName}";
        entry.ExpectedIdentity = $"identity-{id}";
        entry.State = FileOperationJournalState.Succeeded;
        entry.CompletedUtc = completedUtc;
        return entry;
    }

    private static object FindOperationRow(
        OperationCenterWindow window,
        string id) => window.JournalGrid.Items
            .Cast<object>()
            .Single(row => GetOperationRowId(row).Equals(
                id,
                StringComparison.OrdinalIgnoreCase));

    private static string GetOperationRowId(object? row) =>
        row?.GetType()
            .GetProperty("Id", BindingFlags.Instance | BindingFlags.Public)?
            .GetValue(row) as string
        ?? throw new AssertFailedException("操作中心行缺少账本 ID。");

    private static string GetOperationRowText(object? row, string propertyName) =>
        row?.GetType()
            .GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public)?
            .GetValue(row) as string
        ?? throw new AssertFailedException($"操作中心行缺少 {propertyName}。");

    private static void InvokeRefreshView(OperationCenterWindow window)
    {
        MethodInfo refreshViewMethod = typeof(OperationCenterWindow).GetMethod(
            "RefreshView",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new AssertFailedException("未找到操作中心刷新入口。");
        refreshViewMethod.Invoke(window, null);
    }

    private static void StopRefreshTimer(OperationCenterWindow window)
    {
        DispatcherTimer refreshTimer = (DispatcherTimer)(typeof(OperationCenterWindow)
            .GetField("_refreshTimer", BindingFlags.Instance | BindingFlags.NonPublic)?
            .GetValue(window)
            ?? throw new AssertFailedException("未找到操作中心刷新计时器。"));
        refreshTimer.Stop();
    }

    private static XElement FindNamedElement(
        XDocument document,
        XNamespace xaml,
        string name) =>
        document.Descendants().Single(element =>
            string.Equals(
                (string?)element.Attribute(xaml + "Name"),
                name,
                StringComparison.Ordinal));

    private static void AssertTextColumnBinding(
        XDocument document,
        string header,
        string expectedBinding)
    {
        XElement column = document.Descendants().Single(element =>
            element.Name.LocalName == "DataGridTextColumn" &&
            string.Equals(
                (string?)element.Attribute("Header"),
                header,
                StringComparison.Ordinal));
        Assert.AreEqual(expectedBinding, column.Attribute("Binding")?.Value);
    }

    private static XDocument LoadOperationCenterXaml()
    {
        return XDocument.Load(TestProjectFiles.SourcePath("OperationCenterWindow.xaml"));
    }
}

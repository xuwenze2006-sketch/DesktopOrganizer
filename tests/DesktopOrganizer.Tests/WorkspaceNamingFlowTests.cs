using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class WorkspaceNamingFlowTests
{
    [STATestMethod]
    [DataRow("Create")]
    [DataRow("Duplicate")]
    [DataRow("Rename")]
    public void DuplicateName_CanBeCorrectedInSameInputWithoutLosingDraft(string action)
    {
        var (main, layout) = Fixture();
        int presentations = 0;
        var window = Manager(main, dialog =>
        {
            presentations++;
            if (action == "Create") Assert.AreNotEqual("工作", dialog.InputBox.Text);
            dialog.InputBox.Text = "  other  ";
            Assert.IsFalse(dialog.OkButton.IsEnabled);
            Assert.IsFalse(Confirm(dialog));
            Assert.AreEqual("  other  ", dialog.InputBox.Text);
            Assert.AreEqual(Visibility.Visible, dialog.ValidationText.Visibility);
            Assert.AreEqual(2, layout.Workspaces.Count);
            Assert.AreEqual("工作", layout.Workspaces.Single(w => w.Id == "active").Name);

            dialog.InputBox.Text = "  修正后的名称  ";
            Assert.IsTrue(dialog.OkButton.IsEnabled);
            Assert.IsTrue(Confirm(dialog));
            Assert.IsFalse(Confirm(dialog), "排队的第二次确认不应重复提交。");
            return true;
        });

        InvokeAction(window, action);

        Assert.AreEqual(1, presentations);
        Assert.AreEqual(action == "Rename" ? 2 : 3, layout.Workspaces.Count);
        WorkspaceProfileInfo saved = layout.Workspaces.Single(w => w.Name == "修正后的名称");
        Assert.AreEqual(action == "Create" ? saved.Id : "active", layout.ActiveWorkspaceId);
        object selection = window.WorkspaceList.SelectedItem;
        Assert.AreEqual(saved.Id, selection.GetType().GetProperty("Id")!.GetValue(selection));
    }

    [STATestMethod]
    public void CreateBlockedByFileTask_KeepsInputAndCanRetryOnceTaskFinishes()
    {
        var (main, layout) = Fixture();
        Set(main, "_fileOperationCount", 1);
        var window = Manager(main, dialog =>
        {
            dialog.InputBox.Text = "稍后创建";
            Assert.IsFalse(Confirm(dialog));
            Assert.AreEqual("稍后创建", dialog.InputBox.Text);
            Assert.AreEqual(string.Empty, dialog.ResultText);
            StringAssert.Contains(dialog.ValidationText.Text, "真实文件任务正在进行");
            Assert.AreEqual(Visibility.Visible, dialog.ValidationText.Visibility);
            Assert.IsTrue(dialog.OkButton.IsEnabled, "暂时失败应允许原地重试。");
            Assert.AreEqual(2, layout.Workspaces.Count);
            Set(main, "_fileOperationCount", 0);
            Assert.IsTrue(Confirm(dialog));
            return true;
        });
        InvokeAction(window, "Create");
        Assert.AreEqual(3, layout.Workspaces.Count);
        Assert.AreEqual(1, layout.Workspaces.Count(w => w.Name == "稍后创建"));
    }

    [STATestMethod]
    [DataRow("Create")]
    [DataRow("Duplicate")]
    [DataRow("Rename")]
    public void CancelAfterEditing_DoesNotChangeWorkspaces(string action)
    {
        var (main, layout) = Fixture();
        var window = Manager(main, dialog =>
        {
            dialog.InputBox.Text = "未提交名称";
            dialog.Close();
            Assert.IsFalse(Confirm(dialog));
            return false;
        });
        InvokeAction(window, action);
        Assert.AreEqual(2, layout.Workspaces.Count);
        Assert.AreEqual("active", layout.ActiveWorkspaceId);
        CollectionAssert.AreEqual(new[] { "工作", "Other" }, layout.Workspaces.Select(w => w.Name).ToArray());
    }

    [STATestMethod]
    public void Rename_CanRetainOwnNameButRechecksNamesAddedDuringEditing()
    {
        var (main, layout) = Fixture();
        var window = Manager(main, dialog =>
        {
            Assert.IsTrue(dialog.OkButton.IsEnabled);
            dialog.InputBox.Text = "新的名称";
            Assert.IsTrue(dialog.OkButton.IsEnabled);
            layout.Workspaces.Add(new WorkspaceProfileInfo { Id = "late", Name = "新的名称" });
            Assert.IsFalse(Confirm(dialog));
            Assert.IsFalse(dialog.OkButton.IsEnabled);
            dialog.InputBox.Text = "  工作  ";
            Assert.IsTrue(dialog.OkButton.IsEnabled);
            Assert.IsTrue(Confirm(dialog));
            return true;
        });
        InvokeAction(window, "Rename");
        Assert.AreEqual("工作", layout.Workspaces.Single(w => w.Id == "active").Name);
    }

    [STATestMethod]
    public void SubmissionFailure_KeepsFeedbackAndGuardsNestedOrRepeatedConfirmation()
    {
        var dialog = new SimpleInputDialog("输入", "  草稿  ");
        int attempts = 0;
        ConfigureSubmission(dialog, text =>
        {
            Assert.AreEqual("草稿", text);
            attempts++;
            Assert.IsFalse(Confirm(dialog), "提交进行中不可重入。");
            return attempts == 1 ? "暂时失败，请重试。" : null;
        });
        Assert.IsFalse(Confirm(dialog));
        Assert.AreEqual("  草稿  ", dialog.InputBox.Text);
        Assert.AreEqual("暂时失败，请重试。", dialog.ValidationText.Text);
        Assert.IsTrue(Confirm(dialog));
        Assert.AreEqual("草稿", dialog.ResultText);
        Assert.IsFalse(Confirm(dialog));
        Assert.AreEqual(2, attempts);
    }

    [STATestMethod]
    public void InvalidInput_DoesNotSubmitAndCorrectionClearsPreviousError()
    {
        var dialog = new SimpleInputDialog("输入", " ");
        int attempts = 0;
        ConfigureSubmission(dialog, _ => { attempts++; return "提交失败"; });
        dialog.OkButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(0, attempts);
        dialog.InputBox.Text = "有效";
        dialog.OkButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual("提交失败", dialog.ValidationText.Text);
        Assert.AreEqual(string.Empty, dialog.ResultText);
        dialog.InputBox.Text = "修正";
        Assert.AreEqual(Visibility.Collapsed, dialog.ValidationText.Visibility);
        Assert.AreEqual(1, attempts);
    }

    private static WorkspaceManagerWindow Manager(MainWindow main, Func<SimpleInputDialog, bool?> presenter) =>
        new(main, presenter);

    private static bool Confirm(SimpleInputDialog dialog) => dialog.TryAcceptInput();

    private static void ConfigureSubmission(SimpleInputDialog dialog, Func<string, string?> submit) =>
        dialog.ConfigureSubmission(submit);

    private static void InvokeAction(WorkspaceManagerWindow window, string action) =>
        typeof(WorkspaceManagerWindow).GetMethod(action + "_Click", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(window, [window, new RoutedEventArgs()]);

    private static (MainWindow Main, AppLayoutData Layout) Fixture()
    {
        var main = new MainWindow(startQuietly: false, backgroundLayoutWriter: _ => { });
        Set(main, "_layoutWriteProtected", true);
        var layout = (AppLayoutData)typeof(MainWindow).GetField("_appLayout", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(main)!;
        layout.Workspaces.Clear();
        layout.Workspaces.Add(new WorkspaceProfileInfo { Id = "active", Name = "工作" });
        layout.Workspaces.Add(new WorkspaceProfileInfo { Id = "other", Name = "Other" });
        layout.ActiveWorkspaceId = "active";
        return (main, layout);
    }

    private static void Set(MainWindow main, string name, object value) =>
        typeof(MainWindow).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(main, value);
}

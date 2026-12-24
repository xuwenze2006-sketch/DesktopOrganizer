using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using System.Windows;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class ConfigurationConfirmationFlowTests
{
    [STATestMethod]
    [DataRow("Overwrite", false)]
    [DataRow("Overwrite", true)]
    [DataRow("Delete", false)]
    [DataRow("Delete", true)]
    public void WorkspaceAction_DefaultsToCancelAndChangesOnlyConfirmedSnapshot(string action, bool accept)
    {
        var (main, layout) = Fixture();
        layout.Workspaces.Add(new WorkspaceProfileInfo
        {
            Id = "a", Name = "A 工作区",
            Layout = new WorkspaceLayoutState { Groups = [new GroupInfo { Id = "old", Name = "原快照" }] }
        });
        layout.Workspaces.Add(new WorkspaceProfileInfo { Id = "b", Name = "B 工作区" });
        string otherSnapshot = JsonSerializer.Serialize(layout.Workspaces[1]);
        var prompt = new Prompt(accept);
        var window = new WorkspaceManagerWindow(main, showConfirmation: prompt.Show);
        string before = JsonSerializer.Serialize(layout);

        Invoke(window, action + "_Click", window, new RoutedEventArgs());

        prompt.AssertRequestedBy(window, action == "Overwrite" ? "覆盖工作区快照" : "删除工作区");
        StringAssert.Contains(prompt.Message, "A 工作区");
        Assert.AreEqual(otherSnapshot, JsonSerializer.Serialize(layout.Workspaces.Single(w => w.Id == "b")));
        if (!accept)
        {
            Assert.AreEqual(before, JsonSerializer.Serialize(layout));
            Assert.AreEqual("a", SelectedId(window.WorkspaceList.SelectedItem));
            return;
        }
        if (action == "Delete")
        {
            CollectionAssert.AreEqual(new[] { "b" }, layout.Workspaces.Select(w => w.Id).ToArray());
            Assert.AreEqual("b", SelectedId(window.WorkspaceList.SelectedItem));
            Assert.AreEqual("当前布局", layout.Groups.Single().Name);
        }
        else
        {
            Assert.HasCount(2, layout.Workspaces);
            Assert.AreEqual("当前布局", layout.Workspaces.Single(w => w.Id == "a").Layout.Groups.Single().Name);
            Assert.AreEqual("a", SelectedId(window.WorkspaceList.SelectedItem));
        }
    }

    [STATestMethod]
    [DataRow("Close", false)]
    [DataRow("Close", true)]
    [DataRow("Switch", false)]
    [DataRow("Switch", true)]
    [DataRow("Delete", false)]
    [DataRow("Delete", true)]
    public void RuleAction_DefaultsToCancelAndPreservesDraftUntilExplicitConsent(string action, bool accept)
    {
        var (main, layout) = Fixture();
        layout.UserRules.Add(new UserOrganizationRuleInfo { Id = "a", Name = "A 规则" });
        layout.UserRules.Add(new UserOrganizationRuleInfo { Id = "b", Name = "B 规则" });
        layout.Groups.Single().UserRuleId = "a";
        var prompt = new Prompt(accept);
        var window = new RuleManagerWindow(main, showConfirmation: prompt.Show);
        window.RuleNameBox.Text = "A 未保存的草稿";
        window.ActionTargetBox.Text = "未保存的目标";
        string before = JsonSerializer.Serialize(layout);
        var closing = new CancelEventArgs();

        switch (action)
        {
            case "Close": Invoke(window, "RuleManagerWindow_Closing", window, closing); break;
            case "Switch": window.RuleList.SelectedIndex = 1; break;
            case "Delete": Invoke(window, "Delete_Click", window, new RoutedEventArgs()); break;
        }

        prompt.AssertRequestedBy(window, action == "Delete" ? "删除规则" : "放弃未保存修改");
        if (!accept)
        {
            Assert.AreEqual(before, JsonSerializer.Serialize(layout));
            Assert.AreEqual("a", SelectedId(window.RuleList.SelectedItem));
            Assert.AreEqual("A 未保存的草稿", window.RuleNameBox.Text);
            Assert.AreEqual("未保存的目标", window.ActionTargetBox.Text);
            Assert.IsTrue(window.SaveDraftButton.IsEnabled);
            if (action == "Close") Assert.IsTrue(closing.Cancel);
            return;
        }
        if (action == "Delete")
        {
            CollectionAssert.AreEqual(new[] { "b" }, layout.UserRules.Select(r => r.Id).ToArray());
            Assert.AreEqual("b", SelectedId(window.RuleList.SelectedItem));
            Assert.AreEqual("当前布局", layout.Groups.Single().Name);
            Assert.IsNull(layout.Groups.Single().UserRuleId, "已有分组保留为手工分组。");
        }
        else
        {
            Assert.AreEqual(before, JsonSerializer.Serialize(layout), "放弃草稿不应改写已保存规则。");
            if (action == "Close") Assert.IsFalse(closing.Cancel);
            else
            {
                Assert.AreEqual("b", SelectedId(window.RuleList.SelectedItem));
                Assert.AreEqual("B 规则", window.RuleNameBox.Text);
                Assert.IsFalse(window.SaveDraftButton.IsEnabled);
            }
        }
    }

    private sealed class Prompt(bool accept)
    {
        private int _calls;
        private Window? _owner;
        private string _title = string.Empty;
        private MessageBoxButton _buttons;
        private MessageBoxImage _image;
        private MessageBoxResult _defaultResult;
        public string Message { get; private set; } = string.Empty;

        public MessageBoxResult Show(Window owner, string message, string title,
            MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult)
        {
            _calls++;
            (_owner, Message, _title, _buttons, _image, _defaultResult) =
                (owner, message, title, buttons, image, defaultResult);
            return accept ? MessageBoxResult.OK : MessageBoxResult.Cancel;
        }

        public void AssertRequestedBy(Window owner, string title)
        {
            Assert.AreEqual(1, _calls);
            Assert.AreSame(owner, _owner);
            Assert.AreEqual(title, _title);
            Assert.AreEqual(MessageBoxButton.OKCancel, _buttons);
            Assert.AreEqual(MessageBoxImage.Warning, _image);
            Assert.AreEqual(MessageBoxResult.Cancel, _defaultResult,
                "确认框初始回车应取消；破坏性操作需要主动选择确定。");
        }
    }

    private static string SelectedId(object? item)
    {
        Assert.IsNotNull(item);
        return (string)item.GetType().GetProperty("Id")!.GetValue(item)!;
    }

    private static void Invoke(object instance, string method, params object[] arguments) =>
        instance.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(instance, arguments);

    private static (MainWindow Main, AppLayoutData Layout) Fixture()
    {
        var main = new MainWindow(startQuietly: false, backgroundLayoutWriter: _ => { });
        typeof(MainWindow).GetField("_layoutWriteProtected", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(main, true);
        Assert.IsFalse((bool)typeof(MainWindow).GetField("_desktopSnapshotInitialized", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!);
        var layout = (AppLayoutData)typeof(MainWindow).GetField("_appLayout", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
        layout.Workspaces.Clear();
        layout.ActiveWorkspaceId = null;
        layout.UserRules.Clear();
        layout.Groups.Clear();
        layout.Groups.Add(new GroupInfo { Id = "current", Name = "当前布局" });
        return (main, layout);
    }
}

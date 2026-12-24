using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class TagEditorRoundTripFlowTests
{
    [STATestMethod]
    [DataRow("alpha,beta")]
    [DataRow("alpha，beta；gamma")]
    [DataRow("alpha\tbeta")]
    [DataRow("alpha\r\nbeta")]
    [DataRow("\"")]
    [DataRow("a\"b")]
    [DataRow("\"ordinary\"")]
    public void SingleEditor_UnchangedActualTextBoxPreservesCompleteTag(string tag)
    {
        using var fixture = new Fixture(tag);
        List<string> original = fixture.Layout.ItemTags[Fixture.FirstName];

        fixture.Main.EditDesktopItemTags(Fixture.FirstName, dialog =>
        {
            Assert.IsTrue(dialog.TryAcceptInput(), "格式化的现有标签必须能够直接确认。");
            return true;
        });

        CollectionAssert.AreEqual(new[] { tag }, fixture.Layout.ItemTags[Fixture.FirstName]);
        Assert.AreSame(original, fixture.Layout.ItemTags[Fixture.FirstName]);
        Assert.IsFalse(fixture.LayoutDirty);
    }

    [STATestMethod]
    [DataRow("alpha,beta")]
    [DataRow("alpha，beta；gamma")]
    [DataRow("alpha\tbeta")]
    [DataRow("alpha\r\nbeta")]
    [DataRow("\"")]
    [DataRow("a\"b")]
    [DataRow("\"ordinary\"")]
    public void InboxEditor_UnchangedActualTextBoxPreservesCompleteTag(string tag)
    {
        using var fixture = new Fixture(tag);
        var inbox = new InboxWindow(fixture.Main);
        List<string> original = fixture.Layout.ItemTags[Fixture.FirstName];

        inbox.SaveTagsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        CollectionAssert.AreEqual(new[] { tag }, fixture.Layout.ItemTags[Fixture.FirstName]);
        Assert.AreSame(original, fixture.Layout.ItemTags[Fixture.FirstName]);
        Assert.IsFalse(fixture.LayoutDirty);
        Assert.AreEqual(Fixture.FirstName, ((InboxListItemView)inbox.InboxList.SelectedItem).DisplayName);
    }

    [STATestMethod]
    [DataRow("\"alpha,beta")]
    [DataRow("\"alpha,beta\"suffix")]
    public void InboxEditor_InvalidQuotedDraftKeepsTagsAndInput(string draft)
    {
        using var fixture = new Fixture("原标签");
        var inbox = new InboxWindow(fixture.Main);
        object selected = inbox.InboxList.SelectedItem;
        inbox.TagEditorBox.Text = draft;

        inbox.SaveTagsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        CollectionAssert.AreEqual(new[] { "原标签" }, fixture.Layout.ItemTags[Fixture.FirstName]);
        Assert.AreEqual(draft, inbox.TagEditorBox.Text);
        Assert.AreSame(selected, inbox.InboxList.SelectedItem);
        Assert.IsFalse(fixture.LayoutDirty);
        Assert.IsTrue(((Button)inbox.FindName("DiscardTagsButton")).IsEnabled);
        Assert.IsFalse(string.IsNullOrWhiteSpace(inbox.StatusText.Text));
    }

    [STATestMethod]
    public void SingleEditor_InvalidQuotedDraftCannotCloseOrDiscardInput()
    {
        using var fixture = new Fixture("原标签");
        const string draft = "\"alpha,beta";

        fixture.Main.EditDesktopItemTags(Fixture.FirstName, dialog =>
        {
            dialog.InputBox.Text = draft;
            Assert.IsFalse(dialog.TryAcceptInput());
            Assert.AreEqual(draft, dialog.InputBox.Text);
            Assert.IsFalse(dialog.OkButton.IsEnabled);
            return false;
        });

        CollectionAssert.AreEqual(new[] { "原标签" }, fixture.Layout.ItemTags[Fixture.FirstName]);
        Assert.IsFalse(fixture.LayoutDirty);
    }

    [STATestMethod]
    public void SingleEditor_UnvalidatedInvalidResultDoesNotModifyTags()
    {
        using var fixture = new Fixture("原标签");

        fixture.Main.EditDesktopItemTags(Fixture.FirstName, dialog =>
        {
            SetResult(dialog, "\"alpha,beta");
            return true;
        });

        CollectionAssert.AreEqual(new[] { "原标签" }, fixture.Layout.ItemTags[Fixture.FirstName]);
        Assert.IsFalse(fixture.LayoutDirty);
        Assert.IsFalse(string.IsNullOrWhiteSpace(fixture.Main.StatusText.Text));
    }

    [STATestMethod]
    public void BatchRemove_QuotedCompleteTagRemovesOnlyExactTarget()
    {
        using var fixture = new Fixture("alpha,beta");
        foreach (string name in new[] { Fixture.FirstName, Fixture.SecondName })
            fixture.Layout.ItemTags[name] = ["alpha,beta", "alpha", "beta"];

        fixture.Main.EditSelectedItemTags(remove: true, dialog =>
        {
            dialog.InputBox.Text = "\"alpha,beta\"";
            Assert.IsTrue(dialog.TryAcceptInput());
            return true;
        });

        foreach (string name in new[] { Fixture.FirstName, Fixture.SecondName })
            CollectionAssert.AreEqual(new[] { "alpha", "beta" }, fixture.Layout.ItemTags[name]);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void BatchEditor_UnvalidatedInvalidResultDoesNotPartiallyModifySelection(bool remove)
    {
        using var fixture = new Fixture("alpha");

        fixture.Main.EditSelectedItemTags(remove, dialog =>
        {
            SetResult(dialog, "\"alpha,beta");
            return true;
        });

        foreach (string name in new[] { Fixture.FirstName, Fixture.SecondName })
            CollectionAssert.AreEqual(new[] { "alpha" }, fixture.Layout.ItemTags[name]);
        Assert.IsFalse(fixture.LayoutDirty);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void BatchEditor_InvalidQuotedDraftCannotCloseOrDiscardInput(bool remove)
    {
        using var fixture = new Fixture("原标签");
        const string draft = "\"alpha,beta";

        fixture.Main.EditSelectedItemTags(remove, dialog =>
        {
            dialog.InputBox.Text = draft;
            Assert.IsFalse(dialog.TryAcceptInput());
            Assert.AreEqual(draft, dialog.InputBox.Text);
            Assert.IsFalse(dialog.OkButton.IsEnabled);
            return false;
        });

        foreach (string name in new[] { Fixture.FirstName, Fixture.SecondName })
            CollectionAssert.AreEqual(new[] { "原标签" }, fixture.Layout.ItemTags[name]);
        Assert.IsFalse(fixture.LayoutDirty);
    }

    private static void SetResult(SimpleInputDialog dialog, string text) =>
        typeof(SimpleInputDialog).GetProperty(nameof(SimpleInputDialog.ResultText))!.SetValue(dialog, text);

    private sealed class Fixture : IDisposable
    {
        internal const string FirstName = "first.txt";
        internal const string SecondName = "second.txt";
        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        internal MainWindow Main { get; } = new(startQuietly: false, backgroundLayoutWriter: _ => { });
        internal AppLayoutData Layout => Field<AppLayoutData>("_appLayout");
        internal bool LayoutDirty => Field<bool>("_layoutDirty");

        internal Fixture(string tag)
        {
            // 不调用 Show/Loaded，不读用户布局；即使安排了保存，写入委托也只接收内存快照。
            typeof(MainWindow).GetField("_isAttachedToDesktop", PrivateInstance)!.SetValue(Main, true);
            foreach (string name in new[] { FirstName, SecondName })
            {
                var identity = new DesktopItemIdentityInfo { LastKnownPath = $@"C:\IsolatedTagTest\{name}", FileId = name };
                Layout.ItemIdentities[name] = identity;
                Layout.InboxItems[name] = new InboxItemInfo
                {
                    Identity = new DesktopItemIdentityInfo { LastKnownPath = identity.LastKnownPath, FileId = name },
                    DetectedUtc = name == FirstName ? DateTime.UnixEpoch : DateTime.UnixEpoch.AddSeconds(1),
                    ReviewState = InboxReviewState.Pending
                };
                Layout.ItemTags[name] = [tag];
                Field<Dictionary<string, string>>("_desktopItems")[name] = identity.LastKnownPath;
                Field<HashSet<string>>("_selectedItemNames").Add(name);
            }
        }

        private T Field<T>(string name) =>
            (T)typeof(MainWindow).GetField(name, PrivateInstance)!.GetValue(Main)!;

        public void Dispose()
        {
            typeof(MainWindow).GetField("_isClosing", PrivateInstance)!.SetValue(Main, true);
            foreach (FieldInfo field in typeof(MainWindow).GetFields(PrivateInstance)
                         .Where(field => field.FieldType == typeof(DispatcherTimer)))
                ((DispatcherTimer)field.GetValue(Main)!).Stop();
            Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            Field<CancellationTokenSource>("_lifetimeCts").Dispose();
            Field<SemaphoreSlim>("_layoutWriteGate").Dispose();
        }
    }
}

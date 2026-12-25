using System.IO;
using System.Text.Json;
using System.Windows;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopTagContinuityTests
{
    private const string First = "one.txt", Second = "two.txt", Other = "other.txt";

    [STATestMethod]
    [DataRow("same-count", false)]
    [DataRow("same-count", true)]
    [DataRow("more", false)]
    [DataRow("fewer", true)]
    [DataRow("workspace", false)]
    [DataRow("replaced", false)]
    [DataRow("replaced", true)]
    [DataRow("id-lost", false)]
    [DataRow("created", true)]
    [DataRow("path", false)]
    [DataRow("renamed", true)]
    [DataRow("busy", false)]
    [DataRow("undo", true)]
    [DataRow("scan", false)]
    [DataRow("closing", false)]
    public void Batch_RejectsChangedTargetsBeforeWritingAnyTags(string change, bool remove)
    {
        using var f = new Fixture();
        var selection = Seed(f);
        f.Window.EditSelectedItemTags(remove, dialog =>
        {
            switch (change)
            {
                case "same-count": selection.Remove(Second); selection.Add(Other); break;
                case "more": selection.Add(Other); break;
                case "fewer": selection.Remove(First); break;
                case "workspace": f.Layout.ActiveWorkspaceId = "next"; break;
                case "replaced": f.Layout.ItemIdentities[Second].FileId = "new"; break;
                case "id-lost": f.Layout.ItemIdentities[Second].FileId = null; break;
                case "created": f.Layout.ItemIdentities[Second].CreationTimeUtcTicks++; break;
                case "path": f.Items[Second] = Path.Combine(f.Common, Second); break;
                case "renamed":
                    selection.Remove(Second);
                    selection.Add("renamed.txt");
                    f.Items.Remove(Second);
                    f.Items["renamed.txt"] = Path.Combine(f.UserA, "renamed.txt");
                    f.Layout.ItemIdentities.Remove(Second, out var prior);
                    prior!.LastKnownPath = f.Items["renamed.txt"];
                    f.Layout.ItemIdentities["renamed.txt"] = prior;
                    break;
                case "busy": f.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.Items[Second]); break;
                case "undo": f.Layout.UndoItemsAwaitingScan.Add(Second); break;
                case "scan": f.Set("_desktopScanUnavailable", true); break;
                case "closing": f.Set("_isClosing", true); break;
            }
            return CheckDraft(dialog, remove ? "原标签" : "新增");
        });

        foreach (string name in new[] { First, Second, Other })
            CollectionAssert.AreEqual(new[] { "原标签" }, f.Layout.ItemTags[name]);
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
    }

    [STATestMethod]
    [DataRow("tags")]
    [DataRow("tags-cleared")]
    [DataRow("workspace")]
    [DataRow("selection")]
    [DataRow("replaced")]
    [DataRow("id-lost")]
    [DataRow("time-lost")]
    [DataRow("undo")]
    [DataRow("busy")]
    [DataRow("scan")]
    public void Single_DoesNotOverwriteConcurrentEditsOrLoseDraft(string change)
    {
        using var f = new Fixture();
        var selection = Seed(f);
        string? reviewed = null;
        f.Window.EditDesktopItemTags(First, dialog =>
        {
            switch (change)
            {
                case "tags": f.Layout.ItemTags[First].Add("规则标签"); break;
                case "tags-cleared": f.Layout.ItemTags.Remove(First); break;
                case "workspace": f.Layout.ActiveWorkspaceId = "next"; break;
                case "selection": selection.Remove(First); break;
                case "replaced": f.Layout.ItemIdentities[First].FileId = "new"; break;
                case "id-lost": f.Layout.ItemIdentities[First].FileId = null; break;
                case "time-lost": f.Layout.ItemIdentities[First].CreationTimeUtcTicks = null; break;
                case "undo": f.Layout.UndoItemsAwaitingScan.Add(First); break;
                case "busy": f.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.Items[First]); break;
                case "scan": f.Set("_desktopScanUnavailable", true); break;
            }
            reviewed = JsonSerializer.Serialize(f.Layout);
            return CheckDraft(dialog, "编辑中");
        });
        Assert.AreEqual(reviewed, JsonSerializer.Serialize(f.Layout));
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Batch_AppliesDeltaToLatestTagsAndIgnoresUnrelatedChanges(bool remove)
    {
        using var f = new Fixture();
        Seed(f);
        f.Window.EditSelectedItemTags(remove, dialog =>
        {
            f.Layout.ItemTags[Second].Add("同步标签");
            f.Layout.ItemIdentities[First].LastWriteTimeUtcTicks = 240;
            f.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.Items[Other]);
            dialog.InputBox.Text = remove ? "原标签" : "新增";
            Assert.IsTrue(dialog.TryAcceptInput());
            return true;
        });
        if (remove) Assert.IsFalse(f.Layout.ItemTags.ContainsKey(First));
        else Assert.Contains("新增", f.Layout.ItemTags[First]);
        Assert.AreEqual(!remove, f.Layout.ItemTags[Second].Contains("原标签"));
        Assert.AreEqual(!remove, f.Layout.ItemTags[Second].Contains("新增"));
        Assert.Contains("同步标签", f.Layout.ItemTags[Second]);
        CollectionAssert.AreEqual(new[] { "原标签" }, f.Layout.ItemTags[Other]);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AfterConfirmation_RejectsLastMomentReplacement(bool batch)
    {
        using var f = new Fixture();
        Seed(f);
        bool? Confirm(SimpleInputDialog dialog)
        {
            dialog.InputBox.Text = "用户标签";
            Assert.IsTrue(dialog.TryAcceptInput());
            f.Layout.ItemIdentities[First].FileId = "replacement";
            return true;
        }
        if (batch) f.Window.EditSelectedItemTags(false, Confirm);
        else f.Window.EditDesktopItemTags(First, Confirm);
        foreach (string name in new[] { First, Second })
            CollectionAssert.AreEqual(new[] { "原标签" }, f.Layout.ItemTags[name]);
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
    }

    [STATestMethod]
    public void Batch_RejectsEmptyTagsWithoutClosingAndAllowsRetryAfterBusy()
    {
        using var f = new Fixture();
        Seed(f);
        f.Window.EditSelectedItemTags(false, dialog =>
        {
            CheckDraft(dialog, "，；");
            var pending = f.Field<HashSet<string>>("_pendingFileOperationPaths");
            pending.Add(f.Items[Second]);
            CheckDraft(dialog, "草稿");
            pending.Clear();
            Assert.IsTrue(dialog.TryAcceptInput());
            return true;
        });
        Assert.Contains("草稿", f.Layout.ItemTags[First]);
        Assert.Contains("草稿", f.Layout.ItemTags[Second]);
    }

    private static bool CheckDraft(SimpleInputDialog dialog, string draft)
    {
        dialog.InputBox.Text = draft;
        Assert.IsFalse(dialog.TryAcceptInput());
        Assert.AreEqual(Visibility.Visible, dialog.ValidationText.Visibility);
        Assert.AreEqual(draft, dialog.InputBox.Text);
        return false;
    }

    private static HashSet<string> Seed(Fixture f)
    {
        f.Set("_isAttachedToDesktop", true);
        foreach (string name in new[] { First, Second, Other })
        {
            f.Items[name] = Path.Combine(f.UserA, name);
            f.Layout.ItemIdentities[name] = new()
            {
                LastKnownPath = f.Items[name], FileId = name, CreationTimeUtcTicks = 100
            };
            f.Layout.ItemTags[name] = ["原标签"];
        }
        var selection = f.Field<HashSet<string>>("_selectedItemNames");
        selection.UnionWith([First, Second]);
        return selection;
    }
}

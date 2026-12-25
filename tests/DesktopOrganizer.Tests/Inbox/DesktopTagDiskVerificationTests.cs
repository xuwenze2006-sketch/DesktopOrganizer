using System.IO;
using System.Windows;
using System.Windows.Threading;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopTagDiskVerificationTests
{
    private const string First = "a.txt", Last = "z.txt", Renamed = "renamed.txt", Draft = "新标签";

    [STATestMethod]
    [DataRow("replace", false)]
    [DataRow("replace", true)]
    [DataRow("missing", true)]
    [DataRow("shadow", true)]
    [DataRow("identity-gap", true)]
    [DataRow("desktop", false)]
    [DataRow("content", true)]
    [DataRow("rename", false)]
    public void Submit_VerifiesFilesBeforeWatcherNotification(string change, bool batch)
    {
        using var f = new Fixture();
        string path = Seed(f, change == "shadow");
        bool success = change is "content" or "rename", submitted = false;
        bool? Confirm(SimpleInputDialog dialog)
        {
            f.Set("_isAttachedToDesktop", false);
            switch (change)
            {
                case "replace":
                    File.Move(path, Path.Combine(f.Root, Last));
                    File.WriteAllText(path, "replacement");
                    break;
                case "missing": File.Move(path, Path.Combine(f.Root, Last)); break;
                case "shadow": File.WriteAllText(Path.Combine(f.UserA, Last), "override"); break;
                case "desktop": f.UserPath = f.UserB; break;
                case "content": File.AppendAllText(path, " edit"); break;
                case "rename":
                    File.Move(path, Path.Combine(f.UserA, Renamed));
                    f.Refresh();
                    break;
            }
            using var gap = change == "identity-gap" ? new DesktopIdentityContinuityTests.IdentityReadGap(path) : null;
            dialog.InputBox.Text = Draft;
            bool accepted = Submit(dialog);
            submitted = true;
            Assert.AreEqual(success, accepted, dialog.ValidationText.Text);
            if (!accepted) CheckDraft(dialog);
            return accepted;
        }

        if (batch) f.Window.EditSelectedItemTags(remove: false, Confirm);
        else f.Window.EditDesktopItemTags(Last, Confirm);
        Assert.IsTrue(submitted);
        Assert.AreEqual(success && batch, f.Layout.ItemTags[First].Contains(Draft));
        Assert.Contains("原标签", f.Layout.ItemTags[First]);
        if (change == "rename")
        {
            Assert.IsFalse(f.Layout.ItemTags.ContainsKey(Last));
            CollectionAssert.AreEqual(new[] { Draft }, f.Layout.ItemTags[Renamed]);
        }
        else
        {
            Assert.AreEqual(success, f.Layout.ItemTags[Last].Contains(Draft));
            Assert.Contains("原标签", f.Layout.ItemTags[Last]);
        }
    }

    [STATestMethod]
    [DataRow("selection")]
    [DataRow("workspace")]
    [DataRow("busy")]
    [DataRow("tags")]
    [DataRow("merge")]
    [DataRow("close")]
    public void Submit_RechecksWhileVerificationIsPending(string change)
    {
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        bool hold = false;
        using var f = new Fixture(beforePathRead: () =>
        {
            if (!Volatile.Read(ref hold)) return;
            started.Set();
            release.Wait(TimeSpan.FromSeconds(10));
        });
        string path = Seed(f);
        bool? Confirm(SimpleInputDialog dialog)
        {
            f.Set("_isAttachedToDesktop", false);
            dialog.InputBox.Text = Draft;
            Volatile.Write(ref hold, true);
            bool accepted = Submit(dialog, () =>
            {
                try
                {
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    while (!started.Wait(1) && timer.Elapsed < TimeSpan.FromSeconds(5))
                        dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                    Assert.IsTrue(started.IsSet);
                    switch (change)
                    {
                        case "selection": f.Field<HashSet<string>>("_selectedItemNames").Remove(Last); break;
                        case "workspace": f.Layout.ActiveWorkspaceId = "other"; break;
                        case "busy": f.Field<HashSet<string>>("_pendingFileOperationPaths").Add(path); break;
                        case "tags":
                        case "merge": f.Layout.ItemTags[Last].Add("规则追加"); break;
                        case "close": dialog.Close(); break;
                    }
                }
                finally { release.Set(); }
            });
            Assert.AreEqual(change == "merge", accepted);
            if (!accepted && change != "close") CheckDraft(dialog);
            return accepted;
        }

        if (change == "tags") f.Window.EditDesktopItemTags(Last, Confirm);
        else f.Window.EditSelectedItemTags(remove: false, Confirm);
        Assert.IsTrue(started.IsSet);
        foreach (string name in new[] { First, Last })
        {
            Assert.AreEqual(change == "merge", f.Layout.ItemTags[name].Contains(Draft));
            Assert.Contains("原标签", f.Layout.ItemTags[name]);
        }
        if (change is "merge" or "tags") Assert.Contains("规则追加", f.Layout.ItemTags[Last]);
    }

    private static string Seed(Fixture f, bool common = false)
    {
        string path = Path.Combine(common ? f.Common : f.UserA, Last);
        File.WriteAllText(path, "original");
        File.WriteAllText(Path.Combine(f.UserA, First), "retained");
        f.Refresh();
        foreach (string name in new[] { First, Last }) f.Layout.ItemTags[name] = ["原标签"];
        f.Field<HashSet<string>>("_selectedItemNames").UnionWith([First, Last]);
        f.Set("_isAttachedToDesktop", true);
        return path;
    }

    private static void CheckDraft(SimpleInputDialog dialog)
    {
        Assert.AreEqual(Draft, dialog.InputBox.Text);
        Assert.IsTrue(dialog.InputBox.IsEnabled && !dialog.InputBox.IsReadOnly);
        Assert.AreEqual(Visibility.Visible, dialog.ValidationText.Visibility);
        Assert.IsFalse(string.IsNullOrWhiteSpace(dialog.ValidationText.Text));
    }

    private static bool Submit(SimpleInputDialog dialog, Action? during = null)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dialog.Dispatcher));
        try
        {
            var task = dialog.TryAcceptInputAsync();
            during?.Invoke();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (!task.IsCompleted && timer.Elapsed < TimeSpan.FromSeconds(10))
            {
                dialog.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                Thread.Sleep(1);
            }
            Assert.IsTrue(task.IsCompleted);
            return task.GetAwaiter().GetResult();
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }
}

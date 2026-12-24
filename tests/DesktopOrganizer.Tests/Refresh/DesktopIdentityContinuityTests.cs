using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopIdentityContinuityTests
{
    public TestContext TestContext { get; set; } = null!;

    [STATestMethod]
    [DataRow(0)]
    [DataRow(1)]
    public void Refresh_DeletePendingReplacementDoesNotInheritOrganization(int reviewState)
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        const string name = "subject.txt";
        string path = Path.Combine(fixture.UserA, name);
        string replacement = Path.Combine(fixture.Root, "replacement.txt");
        File.WriteAllText(path, "original");
        File.WriteAllText(replacement, "replacement");
        fixture.Refresh();
        DesktopItemIdentityInfo originalIdentity = fixture.Layout.ItemIdentities[name];
        Assert.IsFalse(string.IsNullOrWhiteSpace(originalIdentity.FileId));
        DateTime detected = DateTime.UtcNow.AddDays(-10);
        fixture.Layout.ItemTags[name] = ["原文件标签"];
        fixture.Layout.ItemFirstSeenUtcTicks[name] = detected.Ticks;
        fixture.Layout.ItemLastMovedUtcTicks[name] = detected.Ticks;
        fixture.Layout.InboxItems[name] = new InboxItemInfo
        {
            Identity = originalIdentity, DetectedUtc = detected, UpdatedUtc = detected,
            ReviewState = (InboxReviewState)reviewState
        };

        // A delete-pending file remains enumerable, but Windows refuses a new identity handle.
        using (var heldFile = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete))
        {
            // Closing this handle marks the file delete-pending; heldFile delays final deletion.
            using (var deleteOnClose = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.DeleteOnClose)) { }
            Assert.IsFalse(NativeMethods.TryGetFileIdentity(path, out _), "夹具必须真实制造身份读取失败。");
            Assert.IsTrue(fixture.Scan().Items.ContainsKey(name), "目录枚举必须仍包含正在替换的名称。");
            fixture.Refresh();
            TestContext.WriteLine($"Intermediate accepted FileId: {fixture.Layout.ItemIdentities.GetValueOrDefault(name)?.FileId ?? "<null>"}");
            Assert.AreEqual(originalIdentity.FileId, fixture.Layout.ItemIdentities[name].FileId);
            Assert.AreEqual((InboxReviewState)reviewState, fixture.Layout.InboxItems[name].ReviewState);
            Assert.AreEqual(detected, fixture.Layout.InboxItems[name].DetectedUtc);
            CollectionAssert.AreEqual(new[] { "原文件标签" }, fixture.Layout.ItemTags[name]);
            Assert.IsTrue(fixture.Field<bool>("_desktopScanUnavailable"));
        }
        File.Move(replacement, path);
        fixture.Refresh();
        fixture.Refresh();

        Assert.AreEqual("replacement", File.ReadAllText(path));
        Assert.AreNotEqual(originalIdentity.FileId, fixture.Layout.ItemIdentities[name].FileId);
        Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey(name), "同名新实体不能继承原标签。");
        Assert.IsFalse(fixture.Layout.ItemLastMovedUtcTicks.ContainsKey(name));
        Assert.IsTrue(fixture.Layout.ItemFirstSeenUtcTicks[name] > detected.Ticks);
        Assert.AreEqual(InboxReviewState.Pending, fixture.Layout.InboxItems[name].ReviewState);
        Assert.IsTrue(fixture.Layout.InboxItems[name].DetectedUtc > detected);
        Assert.AreEqual(fixture.Layout.ItemIdentities[name].FileId, fixture.Layout.InboxItems[name].Identity.FileId);
        Assert.IsFalse(fixture.Field<bool>("_desktopScanUnavailable"));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Refresh_RecoveringOriginalIdentityPreservesOrganization(bool directory)
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        const string name = "original.txt";
        string path = Path.Combine(fixture.UserA, name);
        if (directory) Directory.CreateDirectory(path);
        else File.WriteAllText(path, "original");
        fixture.Refresh();
        SeedOrganization(fixture, name);
        string before = JsonSerializer.Serialize(fixture.Layout);
        string visualKind = fixture.VisualKind(path);

        using (var gap = new IdentityReadGap(path))
        {
            AssertUnreadableButEnumerable(fixture, path, name);
            fixture.Refresh();
            Assert.AreEqual(before, JsonSerializer.Serialize(fixture.Layout), "身份未确认时不能改写用户资料。");
            Assert.AreEqual(visualKind, fixture.VisualKind(path));
            Assert.IsTrue(fixture.Field<bool>("_desktopScanUnavailable"));
            StringAssert.Contains(fixture.Window.StatusText.Text, "身份");
        }

        fixture.Refresh();
        Assert.AreEqual(before, JsonSerializer.Serialize(fixture.Layout), "同一文件恢复可读后应完整保留原资料。");
        Assert.IsFalse(fixture.Field<bool>("_desktopScanUnavailable"));
    }

    [STATestMethod]
    public void Refresh_UnreadableIdentityDefersAutomaticRulesAndInboxUntilRetry()
    {
        using var fixture = new DesktopPathRefreshTests.Fixture(safeMode: false);
        const string name = "original.txt";
        string path = Path.Combine(fixture.UserA, name);
        File.WriteAllText(path, "original");
        fixture.Refresh();
        // Keep file creation out of the watcher path; the explicit scan will rebind watchers.
        fixture.Invoke("StopDesktopWatchers");
        fixture.Layout.AutoClassifyNewItems = true;
        fixture.Layout.UserRules.Add(new UserOrganizationRuleInfo
        {
            Name = "加标签", Lifecycle = UserRuleLifecycle.Enabled, Extensions = [".txt"],
            ActionKind = OrganizationRuleActionKind.AddTag, ActionTargetName = "自动标签"
        });

        using (var gap = new IdentityReadGap(path))
        {
            File.WriteAllText(Path.Combine(fixture.UserA, "new.txt"), "new");
            AssertUnreadableButEnumerable(fixture, path, name);
            fixture.Refresh();
            Assert.IsFalse(fixture.Items.ContainsKey("new.txt"));
            Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey(name));
            Assert.IsFalse(fixture.Layout.Groups.Any(group => group.IsAutoCategory));
            Assert.AreEqual(1, fixture.Field<int>("_incompleteScanRetryQueued"));
            fixture.Invoke("StopDesktopWatchers");
            fixture.Invoke("CancelScheduledDesktopRefresh");
        }

        // No watcher or explicit refresh can recover this state: the existing delayed retry must run.
        fixture.WaitForItem("new.txt");
        fixture.WaitForRefreshIdle();
        CollectionAssert.Contains(fixture.Layout.ItemTags[name], "自动标签");
        CollectionAssert.Contains(fixture.Layout.ItemTags["new.txt"], "自动标签");
        Assert.IsTrue(fixture.Layout.Groups.Any(group => group.IsAutoCategory && group.ItemNames.Contains("new.txt")));
        Assert.IsFalse(fixture.Layout.InboxItems.ContainsKey("new.txt"));
        Assert.IsFalse(fixture.Field<bool>("_desktopScanUnavailable"));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Refresh_UnknownOrMigratedPathDoesNotWaitForAnUnrelatedKnownIdentity(bool migrated)
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        const string name = "subject.txt";
        string path = Path.Combine(fixture.UserA, name);
        File.WriteAllText(path, "original");
        fixture.Refresh();
        if (migrated)
        {
            path = Path.Combine(fixture.UserB, name);
            File.WriteAllText(path, "new desktop");
            fixture.UserPath = fixture.UserB;
        }
        else
        {
            // Represents an existing layout from a filesystem that has never supplied stable IDs.
            fixture.Layout.ItemIdentities[name].FileId = null;
            SeedOrganization(fixture, name);
        }

        using (var gap = new IdentityReadGap(path))
        {
            AssertUnreadableButEnumerable(fixture, path, name);
            fixture.Refresh();
            Assert.IsFalse(fixture.Field<bool>("_desktopScanUnavailable"));
            Assert.AreEqual(path, fixture.Items[name]);
            Assert.IsNull(fixture.Layout.ItemIdentities[name].FileId);
        }
        fixture.Refresh();
        Assert.IsFalse(string.IsNullOrWhiteSpace(fixture.Layout.ItemIdentities[name].FileId));
        if (!migrated)
        {
            CollectionAssert.AreEqual(new[] { "原文件标签" }, fixture.Layout.ItemTags[name]);
            Assert.AreEqual(InboxReviewState.Deferred, fixture.Layout.InboxItems[name].ReviewState);
        }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AutoClassification_UnreadableIdentityKeepsLayoutBeforeAndAfterConfirmation(bool duringConfirmation)
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        const string name = "subject.txt";
        string path = Path.Combine(fixture.UserA, name);
        File.WriteAllText(path, "original");
        fixture.Refresh();
        SeedOrganization(fixture, name);
        string before = JsonSerializer.Serialize(fixture.Layout);
        int confirmations = 0;
        IdentityReadGap? gap = duringConfirmation ? null : new IdentityReadGap(path);
        try
        {
            fixture.Classify(_ =>
            {
                confirmations++;
                gap ??= new IdentityReadGap(path);
                AssertUnreadableButEnumerable(fixture, path, name);
                return System.Windows.MessageBoxResult.Yes;
            });
            fixture.WaitForRefreshIdle();
            Assert.AreEqual(duringConfirmation ? 1 : 0, confirmations,
                "预览前身份已不可读时，不应邀请用户确认不可靠的分类计划。");
            Assert.AreEqual(before, JsonSerializer.Serialize(fixture.Layout));
            Assert.IsTrue(fixture.Field<bool>("_desktopScanUnavailable"));
            Assert.IsTrue(fixture.Window.AutoClassifyButton.IsEnabled);
            Assert.IsFalse(fixture.Field<bool>("_autoClassifyInProgress"));
        }
        finally { gap?.Dispose(); }

        fixture.Refresh();
        fixture.Classify(_ => System.Windows.MessageBoxResult.Yes);
        Assert.IsTrue(fixture.Layout.Groups.Any(group => group.IsAutoCategory && group.ItemNames.Contains(name)),
            "身份恢复后应可以重新预览并完成分类。");
    }

    private static void SeedOrganization(DesktopPathRefreshTests.Fixture fixture, string name)
    {
        DateTime detected = DateTime.UtcNow.AddDays(-10);
        fixture.Layout.ItemTags[name] = ["原文件标签"];
        fixture.Layout.ItemFirstSeenUtcTicks[name] = detected.Ticks;
        fixture.Layout.ItemLastMovedUtcTicks[name] = detected.Ticks;
        fixture.Layout.InboxItems[name] = new InboxItemInfo
        {
            Identity = fixture.Layout.ItemIdentities[name], DetectedUtc = detected, UpdatedUtc = detected,
            ReviewState = InboxReviewState.Deferred
        };
    }

    private static void AssertUnreadableButEnumerable(
        DesktopPathRefreshTests.Fixture fixture, string path, string name)
    {
        Assert.IsFalse(NativeMethods.TryGetFileIdentity(path, out _));
        Assert.IsTrue(fixture.Scan().Items.ContainsKey(name));
    }

    internal sealed class IdentityReadGap : IDisposable
    {
        private readonly SafeFileHandle _handle;

        public IdentityReadGap(string path)
        {
            // DELETE access plus full sharing; this owns only a fixture file or empty directory.
            _handle = CreateFileW(path, 0x00010000, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);
            try
            {
                Assert.IsFalse(_handle.IsInvalid, $"Open failed: {Marshal.GetLastWin32Error()}");
                SetDisposition(deletePending: true);
            }
            catch
            {
                _handle.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            try { SetDisposition(deletePending: false); }
            finally { _handle.Dispose(); }
        }

        private void SetDisposition(bool deletePending)
        {
            byte value = deletePending ? (byte)1 : (byte)0;
            bool changed = SetFileInformationByHandle(_handle, 4, ref value, 1);
            Assert.IsTrue(changed, $"Disposition failed: {Marshal.GetLastWin32Error()}");
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, uint share,
            IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle handle, int informationClass,
            ref byte information, uint size);
    }
}

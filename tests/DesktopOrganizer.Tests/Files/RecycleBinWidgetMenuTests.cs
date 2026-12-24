using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Fixture = DesktopOrganizer.Tests.DesktopFileClipboardTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class RecycleBinWidgetMenuTests
{
    [STATestMethod]
    public void WidgetMenu_UsesTheIconMenuThemeForItsThreeCommands()
    {
        using var fixture = new Fixture();
        var window = fixture.Window;
        var menu = window.RecycleBinWidget.ContextMenu;
        var iconMenu = window.CreateIconContextMenu(fixture.Source, "source.txt", null);
        var fluentTheme = iconMenu.Resources.MergedDictionaries.Single(dictionary =>
            dictionary.Source?.OriginalString.Contains("PresentationFramework.Fluent;", StringComparison.Ordinal) == true);
        Assert.IsTrue(menu.Resources.MergedDictionaries.Contains(fluentTheme));
        Assert.IsNotNull(menu.Style);
        Assert.AreSame(iconMenu.Style, menu.Style);

        var commands = menu.Items.OfType<MenuItem>().ToArray();
        CollectionAssert.AreEqual(new[] { "打开回收站", "清空回收站…", "隐藏回收站组件" },
            commands.Select(item => (string)item.Header).ToArray());
        foreach (var command in commands)
            Assert.IsInstanceOfType<TextBlock>(command.Icon, command.Header.ToString());
        Assert.AreSame(window.RecycleBinContextEmptyMenuItem, commands[1]);

        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.AreSame(menu, fixture.Field<ContextMenu?>("_openGroupContextMenu"));
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        Assert.IsNull(fixture.Field<ContextMenu?>("_openGroupContextMenu"));
    }

    [STATestMethod]
    public void ClearCommand_TracksReservationsAndJournalProtection()
    {
        using var fixture = new Fixture();
        var window = fixture.Window;
        object? Invoke(string method, params object?[] args) => typeof(MainWindow)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);
        var status = new RecycleBinStatus(true, 2, 100, 0);
        Invoke("ApplyRecycleBinStatus", status);
        Check(true);
        object?[] reservation = { new[] { fixture.Source }, "文件正在使用", null };
        Assert.IsTrue((bool)Invoke("TryReserveFileOperation", reservation)!);
        Check(false);
        Invoke("ApplyRecycleBinStatus", status);
        Check(false);
        Invoke("ReleaseFileOperation", reservation[2]);
        Check(true);

        Invoke("ProtectFileOperationJournal", "测试保护");
        Check(false);
        Invoke("ApplyRecycleBinStatus", status);
        Check(false);

        void Check(bool enabled)
        {
            Assert.AreEqual(enabled, window.RecycleBinEmptyButton.IsEnabled);
            Assert.AreEqual(enabled, window.RecycleBinContextEmptyMenuItem.IsEnabled);
        }
    }

    [STATestMethod]
    public void ClearCommand_ActiveEmptyRejectsEvenUnrelatedPaths()
    {
        using var fixture = new Fixture();
        fixture.Set("_isRecycleBinEmptying", true);
        object?[] args = { new[] { fixture.Source }, "受保护", null };
        var reserved = (bool)typeof(MainWindow).GetMethod("TryReserveFileOperation",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(fixture.Window, args)!;
        Assert.IsFalse(reserved);
        Assert.IsEmpty(fixture.Field<HashSet<string>>("_pendingFileOperationPaths"));
        Assert.AreEqual(0, fixture.Field<int>("_fileOperationCount"));
    }

    [STATestMethod]
    public void ClearCommand_ExclusiveReservationBlocksBothDirectionsUntilRelease()
    {
        using var fixture = new Fixture();
        var window = fixture.Window;
        object? Invoke(string method, params object?[] args) => typeof(MainWindow)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);
        string key = ShellItemLocation.Encode(ShellDesktopItemPolicy.RecycleBinParsingName, true);
        Invoke("ApplyRecycleBinStatus", new RecycleBinStatus(true, 2, 100, 0));
        object?[] file = { new[] { fixture.Source }, "文件正在使用", null };
        object?[] empty = { new[] { key }, "回收站正在使用", null };
        Assert.IsTrue((bool)Invoke("TryReserveFileOperation", file)!);
        Assert.IsFalse((bool)Invoke("TryReserveFileOperation", empty)!);
        Invoke("ReleaseFileOperation", file[2]);
        Assert.IsTrue((bool)Invoke("TryReserveFileOperation", empty)!);
        Assert.IsTrue(fixture.Field<bool>("_isRecycleBinEmptying"));
        Assert.AreEqual("清理中…", window.RecycleBinEmptyButton.Content);
        Assert.IsFalse((bool)Invoke("TryReserveFileOperation", file)!);
        Invoke("ReleaseFileOperation", empty[2]);
        Assert.IsFalse(fixture.Field<bool>("_isRecycleBinEmptying"));
        Assert.AreEqual("清空", window.RecycleBinEmptyButton.Content);
        Assert.IsTrue(window.RecycleBinEmptyButton.IsEnabled);
        Assert.IsTrue(window.RecycleBinContextEmptyMenuItem.IsEnabled);
        Assert.IsEmpty(fixture.Field<HashSet<string>>("_pendingFileOperationPaths"));
    }

    [STATestMethod]
    public void Refresh_ChangeDuringPollDiscardsStaleResultAndQueriesOnceMore()
    {
        using var fixture = new Fixture();
        var window = fixture.Window;
        object? Invoke(string method, params object?[] args) => typeof(MainWindow)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);
        var empty = new RecycleBinStatus(true, 0, 0, 0);
        Invoke("ApplyRecycleBinStatus", empty);
        using var release = new ManualResetEventSlim();
        int queries = 0;
        bool staleApplied = false;
        window.RecycleBinEmptyButton.IsEnabledChanged += (_, e) => staleApplied |= (bool)e.NewValue;
        RecycleBinStatus Query()
        {
            release.Wait(TimeSpan.FromSeconds(5));
            return Interlocked.Increment(ref queries) == 1 ? new RecycleBinStatus(true, 2, 100, 0) : empty;
        }
        fixture.RunFileCommand(() =>
        {
            var poll = (Task)Invoke("RefreshRecycleBinStatusAsync", (Func<RecycleBinStatus>)Query)!;
            try
            {
                Invoke("RequestRecycleBinStatusRefresh", true);
                Invoke("RequestRecycleBinStatusRefresh", true);
            }
            finally { release.Set(); }
            return poll;
        });
        Assert.AreEqual(2, queries);
        Assert.IsFalse(staleApplied);
        Assert.AreEqual(empty, fixture.Field<RecycleBinStatus>("_recycleBinStatus"));
        Assert.IsFalse(window.RecycleBinContextEmptyMenuItem.IsEnabled);
    }

    [STATestMethod]
    public void ClearCommand_TracksStatusChangesOnTheExistingMenu()
    {
        using var fixture = new Fixture();
        var window = fixture.Window;
        var clear = window.RecycleBinWidget.ContextMenu.Items.OfType<MenuItem>()
            .Single(item => Equals(item.Header, "清空回收站…"));
        var applyStatus = typeof(MainWindow).GetMethod("ApplyRecycleBinStatus",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        Assert.IsFalse(clear.IsEnabled);
        Check(new RecycleBinStatus(true, 0, 0, 0), expected: false);
        Check(new RecycleBinStatus(true, 2, 100, 0), expected: true);
        fixture.Set("_isRecycleBinEmptying", true);
        Check(new RecycleBinStatus(true, 2, 100, 0), expected: false);
        fixture.Set("_isRecycleBinEmptying", false);
        Check(new RecycleBinStatus(true, 2, 100, 0), expected: true);
        Check(new RecycleBinStatus(false, 0, 0, -1), expected: false);

        void Check(RecycleBinStatus status, bool expected)
        {
            applyStatus.Invoke(window, [status]);
            Assert.AreEqual(expected, clear.IsEnabled);
            Assert.AreEqual(expected, window.RecycleBinEmptyButton.IsEnabled);
        }
    }
}

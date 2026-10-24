using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopIconContentRefreshTests
{
    public TestContext TestContext { get; set; } = null!;

    [STATestMethod]
    public void SharedIcons_UseOneSuccessfulLoadAndFillEveryVisual()
    {
        using var loader = new ControlledIconLoader();
        using var fixture = new DesktopPathRefreshTests.Fixture(iconLoadService: loader.Service);
        WriteFiles(fixture, 12);
        loader.Hold();
        try
        {
            fixture.Refresh();
            Assert.HasCount(1, fixture.Field<System.Collections.IDictionary>("_queuedIconLoads"));
            Assert.HasCount(1, fixture.Field<System.Collections.IDictionary>("_pendingIconVisuals"));
        }
        finally { loader.Release(); }
        fixture.WaitForIcons();
        Assert.AreEqual(1, loader.LoadCount);
        BitmapSource source = fixture.Field<Dictionary<string, BitmapSource?>>("_iconCache")["ext:.txt"]!;
        Assert.IsNotNull(source);
        Assert.IsTrue(source.IsFrozen);
        foreach (FrameworkElement visual in Visuals(fixture).Values)
            Assert.AreSame(source, IconImage(visual).Source);
    }

    [STATestMethod]
    public void ContentChange_ReusesSharedIconsAndPublishesNewWriteTime()
    {
        using var loader = new ControlledIconLoader();
        using var fixture = new DesktopPathRefreshTests.Fixture(iconLoadService: loader.Service);
        WriteFiles(fixture, 12);
        fixture.Refresh();
        fixture.WaitForIcons();
        var before = new Dictionary<string, FrameworkElement>(Visuals(fixture));
        BitmapSource source = (BitmapSource)IconImage(before["file00.txt"]).Source;
        string fileId = fixture.Layout.ItemIdentities["file00.txt"].FileId!;
        int loadsBefore = loader.LoadCount;
        DateTime changedTime = new(2025, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        File.AppendAllText(Path.Combine(fixture.UserA, "file00.txt"), ".");
        File.SetLastWriteTimeUtc(Path.Combine(fixture.UserA, "file00.txt"), changedTime);
        var recorder = new DesktopRefreshPerformanceRecorder();
        fixture.Window.RefreshPerformanceRecorder = recorder;
        fixture.Refresh();
        fixture.Window.RefreshPerformanceRecorder = null;
        fixture.WaitForIcons();
        int reused = before.Count(pair => ReferenceEquals(pair.Value, Visuals(fixture)[pair.Key]));
        TestContext.WriteLine($"created={12 - reused}, reused={reused}, loads={loader.LoadCount - loadsBefore}");
        Assert.IsTrue(recorder.Completed);
        Assert.AreEqual(changedTime.Ticks, fixture.Layout.ItemIdentities["file00.txt"].LastWriteTimeUtcTicks);
        Assert.AreEqual(fileId, fixture.Layout.ItemIdentities["file00.txt"].FileId);
        Assert.AreEqual(12, reused, "普通文件内容变化不应重建共享类型图标。");
        Assert.AreEqual(loadsBefore, loader.LoadCount);
        Assert.AreSame(source, IconImage(Visuals(fixture)["file00.txt"]).Source);
    }

    [STATestMethod]
    [DataRow("rename")]
    [DataRow("remove")]
    [DataRow("replace")]
    public void InFlightSharedIcon_SurvivesFileChangesAndCompletesCurrentVisuals(string change)
    {
        using var loader = new ControlledIconLoader();
        using var fixture = new DesktopPathRefreshTests.Fixture(iconLoadService: loader.Service);
        loader.Hold();
        try
        {
            WriteFiles(fixture, 2);
            fixture.Refresh();
            Assert.IsTrue(SpinWait.SpinUntil(() => loader.LoadCount > 0, TimeSpan.FromSeconds(5)));
            IconLoadRequestKey request = CurrentRequest(fixture, "ext:.txt");
            string path = Path.Combine(fixture.UserA, "file00.txt");
            switch (change)
            {
                case "rename": File.Move(path, Path.Combine(fixture.UserA, "renamed.txt")); break;
                case "remove": File.Delete(path); break;
                case "replace":
                    File.Move(path, Path.Combine(fixture.Root, "original-in-flight.txt"));
                    File.WriteAllText(path, "replacement");
                    break;
                default: Assert.Fail("未知变更。"); break;
            }
            fixture.Refresh();
            Assert.AreEqual(request, CurrentRequest(fixture, "ext:.txt"), "在途类型图标不依赖原文件路径。");
        }
        finally { loader.Release(); }

        fixture.WaitForIcons();
        Assert.AreEqual(1, loader.LoadedKeys.Count(key => key == "ext:.txt"));
        BitmapSource source = fixture.Field<Dictionary<string, BitmapSource?>>("_iconCache")["ext:.txt"]!;
        Assert.IsNotNull(source);
        Assert.IsTrue(source.IsFrozen);
        foreach (FrameworkElement visual in Visuals(fixture).Values)
            Assert.AreSame(source, IconImage(visual).Source);
    }

    [STATestMethod]
    public void SamePathReplacement_PublishesNewIdentityAndReusesSharedIcon()
    {
        using var loader = new ControlledIconLoader();
        using var fixture = new DesktopPathRefreshTests.Fixture(iconLoadService: loader.Service);
        WriteFiles(fixture, 2);
        fixture.Refresh();
        fixture.WaitForIcons();
        FrameworkElement peer = Visuals(fixture)["file01.txt"];
        BitmapSource source = (BitmapSource)IconImage(peer).Source;
        string oldFileId = fixture.Layout.ItemIdentities["file00.txt"].FileId!;
        Assert.IsFalse(string.IsNullOrWhiteSpace(oldFileId));
        int loadsBefore = loader.LoadCount;
        string path = Path.Combine(fixture.UserA, "file00.txt");
        // 保留旧文件，避免删除后新建时文件系统复用同一个 FileId。
        File.Move(path, Path.Combine(fixture.Root, "original.txt"));
        File.WriteAllText(path, "replacement");

        fixture.Refresh();
        fixture.WaitForIcons();

        string? newFileId = fixture.Layout.ItemIdentities["file00.txt"].FileId;
        Assert.IsFalse(string.IsNullOrWhiteSpace(newFileId));
        Assert.AreNotEqual(oldFileId, newFileId);
        Assert.AreSame(peer, Visuals(fixture)["file01.txt"]);
        Assert.AreSame(source, IconImage(peer).Source);
        Assert.AreSame(source, IconImage(Visuals(fixture)["file00.txt"]).Source);
        Assert.AreEqual(loadsBefore, loader.LoadCount);
    }

    [STATestMethod]
    public void AddedAndRemovedOrdinaryFile_ReusesPeerVisualAndSharedIcon()
    {
        using var loader = new ControlledIconLoader();
        using var fixture = new DesktopPathRefreshTests.Fixture(iconLoadService: loader.Service);
        WriteFiles(fixture, 1);
        fixture.Refresh();
        fixture.WaitForIcons();
        FrameworkElement peer = Visuals(fixture)["file00.txt"];
        BitmapSource source = (BitmapSource)IconImage(peer).Source;
        int loadsBefore = loader.LoadCount;
        string addedPath = Path.Combine(fixture.UserA, "added.txt");
        File.WriteAllText(addedPath, "added");

        fixture.Refresh();
        fixture.WaitForIcons();

        Assert.AreSame(peer, Visuals(fixture)["file00.txt"]);
        Assert.AreSame(source, IconImage(Visuals(fixture)["added.txt"]).Source);
        Assert.AreEqual(loadsBefore, loader.LoadCount);
        File.Delete(addedPath);

        fixture.Refresh();
        fixture.WaitForIcons();

        Assert.IsFalse(fixture.Items.ContainsKey("added.txt"));
        Assert.IsFalse(Visuals(fixture).ContainsKey("added.txt"));
        Assert.AreSame(peer, Visuals(fixture)["file00.txt"]);
        Assert.AreSame(source, IconImage(peer).Source);
        Assert.AreEqual(loadsBefore, loader.LoadCount);
    }

    [STATestMethod]
    [DataRow("add")]
    [DataRow("remove")]
    [DataRow("rename")]
    public void OrdinaryFileChange_RetriesCachedNullSharedIcon(string change)
    {
        using var loader = new ControlledIconLoader();
        using var fixture = new DesktopPathRefreshTests.Fixture(iconLoadService: loader.Service);
        WriteFiles(fixture, 2);
        fixture.Refresh();
        fixture.WaitForIcons();
        // 模拟此前提取失败已经发布的缓存状态；下一次实际快照变化应允许重试。
        fixture.Field<Dictionary<string, BitmapSource?>>("_iconCache")["ext:.txt"] = null;
        int loadsBefore = loader.LoadCount;
        string path = Path.Combine(fixture.UserA, "file01.txt");
        switch (change)
        {
            case "add": File.WriteAllText(Path.Combine(fixture.UserA, "added.txt"), "added"); break;
            case "remove": File.Delete(path); break;
            case "rename": File.Move(path, Path.Combine(fixture.UserA, "renamed.txt")); break;
            default: Assert.Fail("未知变更。"); break;
        }

        fixture.Refresh();
        fixture.WaitForIcons();

        Assert.AreEqual(loadsBefore + 1, loader.LoadCount);
        BitmapSource? source = fixture.Field<Dictionary<string, BitmapSource?>>("_iconCache")["ext:.txt"];
        Assert.IsNotNull(source);
        foreach (FrameworkElement visual in Visuals(fixture).Values)
            Assert.AreSame(source, IconImage(visual).Source);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FileAndFolderConversion_InvalidatesFolderIconAndKeepsSharedPeer(bool initiallyFolder)
    {
        using var loader = new ControlledIconLoader();
        using var fixture = new DesktopPathRefreshTests.Fixture(iconLoadService: loader.Service);
        WriteFiles(fixture, 1);
        string path = Path.Combine(fixture.UserA, "subject.txt");
        if (initiallyFolder) Directory.CreateDirectory(path);
        else File.WriteAllText(path, "file");
        fixture.Refresh();
        fixture.WaitForIcons();
        FrameworkElement peer = Visuals(fixture)["file00.txt"];
        FrameworkElement subject = Visuals(fixture)["subject.txt"];
        BitmapSource source = (BitmapSource)IconImage(peer).Source;
        int folderVersion = CurrentRequest(fixture, "folder:" + path).CacheVersion;
        int sharedLoads = loader.LoadedKeys.Count(key => key == "ext:.txt");
        if (initiallyFolder)
        {
            Directory.Delete(path);
            File.WriteAllText(path, "replacement file");
        }
        else
        {
            File.Delete(path);
            Directory.CreateDirectory(path);
        }

        fixture.Refresh();
        fixture.WaitForIcons();

        Assert.AreEqual(initiallyFolder ? "ext:.txt" : "folder:" + path, fixture.IconCacheKey(path));
        Assert.AreEqual(initiallyFolder ? "file-system-file" : "file-system-folder", fixture.VisualKind(path));
        Assert.IsTrue(CurrentRequest(fixture, "folder:" + path).CacheVersion > folderVersion);
        Assert.AreNotSame(subject, Visuals(fixture)["subject.txt"]);
        Assert.AreSame(peer, Visuals(fixture)["file00.txt"]);
        Assert.AreSame(source, IconImage(peer).Source);
        Assert.AreEqual(sharedLoads, loader.LoadedKeys.Count(key => key == "ext:.txt"));
        if (initiallyFolder)
            Assert.AreSame(source, IconImage(Visuals(fixture)["subject.txt"]).Source);
        else
            Assert.IsNotNull(fixture.Field<Dictionary<string, BitmapSource?>>("_iconCache")["folder:" + path]);
    }

    [STATestMethod]
    public void ForceRefresh_ReloadsSharedIconAndRejectsOldGeneration()
    {
        using var loader = new ControlledIconLoader();
        using var fixture = new DesktopPathRefreshTests.Fixture(iconLoadService: loader.Service);
        WriteFiles(fixture, 2);
        fixture.Refresh();
        fixture.WaitForIcons();
        FrameworkElement before = Visuals(fixture)["file00.txt"];
        BitmapSource source = (BitmapSource)IconImage(before).Source;
        IconLoadRequestKey oldRequest = CurrentRequest(fixture, "ext:.txt");
        int loadsBefore = loader.LoadedKeys.Count(key => key == "ext:.txt");

        fixture.Refresh(clearIconCache: true);
        fixture.WaitForIcons();

        Assert.AreNotSame(before, Visuals(fixture)["file00.txt"]);
        // 强制刷新还会加载回收站的独立 Shell 图标；这里核对共享文件图标的加载数。
        TestContext.WriteLine($"force-refresh loads: {string.Join(", ", loader.LoadedKeys)}");
        Assert.AreEqual(loadsBefore + 1, loader.LoadedKeys.Count(key => key == "ext:.txt"));
        BitmapSource replacement = (BitmapSource)IconImage(Visuals(fixture)["file00.txt"]).Source;
        Assert.AreNotSame(source, replacement);
        CompleteOldRequest(fixture, oldRequest, source);
        Assert.AreSame(replacement, fixture.Field<Dictionary<string, BitmapSource?>>("_iconCache")["ext:.txt"]);
    }

    [STATestMethod]
    [DataRow(".exe")]
    [DataRow(".lnk")]
    [DataRow(".url")]
    [DataRow(".ico")]
    public void FileSpecificContentChange_ReloadsOwnIconAndRejectsOldVersion(string extension)
    {
        using var loader = new ControlledIconLoader();
        using var fixture = new DesktopPathRefreshTests.Fixture(iconLoadService: loader.Service);
        WriteFiles(fixture, 1);
        string name = "tool" + extension;
        string path = Path.Combine(fixture.UserA, name);
        File.WriteAllText(path, "fixture");
        fixture.Refresh();
        fixture.WaitForIcons();
        FrameworkElement stable = Visuals(fixture)["file00.txt"];
        FrameworkElement before = Visuals(fixture)[name];
        BitmapSource source = (BitmapSource)IconImage(before).Source;
        IconLoadRequestKey oldRequest = CurrentRequest(fixture, "path:" + path);
        int loadsBefore = loader.LoadCount;

        File.AppendAllText(path, ".");
        File.SetLastWriteTimeUtc(path, new DateTime(2025, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        fixture.Refresh();
        fixture.WaitForIcons();

        Assert.AreSame(stable, Visuals(fixture)["file00.txt"]);
        Assert.AreNotSame(before, Visuals(fixture)[name]);
        Assert.AreEqual(loadsBefore + 1, loader.LoadCount);
        BitmapSource replacement = (BitmapSource)IconImage(Visuals(fixture)[name]).Source;
        Assert.AreNotSame(source, replacement);
        CompleteOldRequest(fixture, oldRequest, source);
        Assert.AreSame(replacement, fixture.Field<Dictionary<string, BitmapSource?>>("_iconCache")["path:" + path]);
    }

    [STATestMethod]
    public void ContentChange_UpdatesModifiedTimeSortWithoutReloadingSharedIcon()
    {
        using var loader = new ControlledIconLoader();
        using var fixture = new DesktopPathRefreshTests.Fixture(iconLoadService: loader.Service);
        WriteFiles(fixture, 3);
        DateTime start = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Path.Combine(fixture.UserA, "file00.txt"), start);
        File.SetLastWriteTimeUtc(Path.Combine(fixture.UserA, "file01.txt"), start.AddDays(1));
        var group = new GroupInfo
        {
            Id = "modified-sort", Name = "时间排序", IsSizeLocked = true, IsCollapsed = true,
            SortMode = GroupSortMode.ModifiedTime, ItemNames = ["file00.txt", "file01.txt"]
        };
        fixture.Layout.Groups.Add(group);
        fixture.Refresh();
        fixture.WaitForIcons();
        var panels = fixture.Field<Dictionary<string, VirtualizingGroupPanel>>("_groupItemPanels");
        CollectionAssert.AreEqual(new[] { "file01.txt", "file00.txt" }, panels[group.Id].GetItemNamesSnapshot().ToArray());
        FrameworkElement stable = Visuals(fixture)["file02.txt"];
        int loadsBefore = loader.LoadCount;

        File.AppendAllText(Path.Combine(fixture.UserA, "file00.txt"), ".");
        File.SetLastWriteTimeUtc(Path.Combine(fixture.UserA, "file00.txt"), start.AddDays(2));
        fixture.Refresh();
        fixture.WaitForIcons();

        CollectionAssert.AreEqual(new[] { "file00.txt", "file01.txt" }, panels[group.Id].GetItemNamesSnapshot().ToArray());
        Assert.AreEqual(start.AddDays(2).Ticks, fixture.Layout.ItemIdentities["file00.txt"].LastWriteTimeUtcTicks);
        Assert.AreSame(stable, Visuals(fixture)["file02.txt"]);
        Assert.AreEqual(loadsBefore, loader.LoadCount);
    }

    private static IconLoadRequestKey CurrentRequest(DesktopPathRefreshTests.Fixture fixture, string key) =>
        new(key, fixture.Field<int>("_iconVisualGeneration"),
            fixture.Field<Dictionary<string, int>>("_iconCacheVersions").GetValueOrDefault(key));

    private static void CompleteOldRequest(DesktopPathRefreshTests.Fixture fixture, IconLoadRequestKey request, BitmapSource source) =>
        typeof(MainWindow).GetMethod("ApplyCompletedIconLoad", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(fixture.Window, [new IconLoadResult(request, source, TimeSpan.Zero)]);

    private static void WriteFiles(DesktopPathRefreshTests.Fixture fixture, int count)
    {
        for (int i = 0; i < count; i++)
            File.WriteAllText(Path.Combine(fixture.UserA, $"file{i:D2}.txt"), "content");
    }

    private static Dictionary<string, FrameworkElement> Visuals(DesktopPathRefreshTests.Fixture fixture) =>
        fixture.Field<Dictionary<string, FrameworkElement>>("_freeIconVisuals");

    private static Image IconImage(FrameworkElement visual) =>
        ((Grid)((StackPanel)((Border)visual).Child).Children[0]).Children.OfType<Image>().Single();
}

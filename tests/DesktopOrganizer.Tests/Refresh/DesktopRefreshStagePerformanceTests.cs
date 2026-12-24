using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopRefreshStagePerformanceTests
{
    private static readonly string[] Extensions = [".txt", ".md", ".csv", ".pdf"];
    private static readonly string[] Scenarios = ["unchanged", "single-change", "batch-rename"];
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void Recorder_SeparatesStagesAndCountsSynchronousAllocations()
    {
        var recorder = new DesktopRefreshPerformanceRecorder();
        var scope = recorder.Start("first");
        byte[] first = new byte[4096];
        scope.Next("second");
        byte[] second = new byte[8192];
        scope.Dispose();
        scope.Dispose();
        GC.KeepAlive(first);
        GC.KeepAlive(second);

        Assert.HasCount(2, recorder.Samples);
        Assert.AreEqual("first", recorder.Samples[0].Stage);
        Assert.IsGreaterThanOrEqualTo(4096L, recorder.Samples[0].AllocatedBytes!.Value);
        Assert.IsGreaterThanOrEqualTo(8192L, recorder.Samples[1].AllocatedBytes!.Value);
    }

    [TestMethod]
    public void Recorder_CrossThreadTotalsDoNotReportAllocationDeltas()
    {
        var recorder = new DesktopRefreshPerformanceRecorder();
        var scope = recorder.Start("total", measureAllocations: false);
        Assert.IsNull(DisposeOnDedicatedThread(scope));
        Assert.IsNull(recorder.Samples.Single().AllocatedBytes);
    }

    [TestMethod]
    public void Recorder_RejectsCrossThreadAllocationMeasurement()
    {
        var recorder = new DesktopRefreshPerformanceRecorder();
        using var scope = recorder.Start("sync-only");
        Assert.IsInstanceOfType<InvalidOperationException>(DisposeOnDedicatedThread(scope));
        Assert.HasCount(0, recorder.Samples);
    }

    private static Exception? DisposeOnDedicatedThread(DesktopRefreshPerformanceRecorder.Scope scope)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { scope.Dispose(); }
            catch (Exception exception) { failure = exception; }
        }) { IsBackground = true };
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(10)), "测量线程未及时退出。");
        return failure;
    }

    [STATestMethod]
    public void IncompleteScan_IsNotMarkedAsCompletedMeasurement()
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        fixture.UserPath = string.Empty;
        var recorder = new DesktopRefreshPerformanceRecorder();
        fixture.Window.RefreshPerformanceRecorder = recorder;
        fixture.Refresh();
        Assert.IsFalse(recorder.Completed);
        Assert.IsTrue(fixture.Field<bool>("_desktopScanUnavailable"));
        Assert.IsFalse(recorder.Samples.Any(stage => stage.Stage == "compare"));
    }

    [STATestMethod]
    public void ActualRefresh_RecordsThreeScenariosWithoutChangingIdentityOrReviewState()
    {
        string? outputDirectory = Environment.GetEnvironmentVariable("DESKTOPORGANIZER_REFRESH_PROFILE_DIR");
        bool export = !string.IsNullOrWhiteSpace(outputDirectory);
        // 常规回归只验证小夹具；显式性能运行覆盖规模并输出全部原始样本，不设机器相关耗时门禁。
        foreach (int count in export ? new[] { 50, 200, 1000 } : new[] { 12 })
        {
            List<RefreshSample> samples = Scenarios.SelectMany(scenario =>
                RunScenario(count, scenario, warmups: export ? 3 : 1, iterations: export ? 9 : 1)).ToList();
            if (export)
            {
                Directory.CreateDirectory(outputDirectory!);
                File.WriteAllText(Path.Combine(outputDirectory!, $"refresh-{count}.json"), JsonSerializer.Serialize(new
                {
                    MeasuredUtc = DateTime.UtcNow,
                    Runtime = Environment.Version.ToString(),
                    Environment.ProcessorCount,
                    Profile = "separate fixture per scenario; temporary local files; four extensions; free icons; 25% deferred inbox; safe mode; no watcher events; controlled frozen bitmap with real queue and UI completion; completion drained between samples; fixed 1920x1080 geometry; no Show/Loaded; deferred persistence excluded",
                    WarmupsPerScenario = 3,
                    Samples = samples
                }, new JsonSerializerOptions { WriteIndented = true }));
            }
            foreach (var group in samples.GroupBy(sample => sample.Scenario))
            {
                double total = Median(group.Select(sample => Stage(sample, "refresh-total").Milliseconds));
                double ui = Median(group.Select(sample => Stage(sample, "ui-total").Milliseconds));
                TestContext.WriteLine($"{count} items / {group.Key}: total median {total:F3} ms, UI median {ui:F3} ms; created {group.First().Created}, reused {group.First().Reused}");
            }
        }
    }

    private static List<RefreshSample> RunScenario(int count, string scenario, int warmups, int iterations)
    {
        using var loader = new ControlledIconLoader();
        using var fixture = new DesktopPathRefreshTests.Fixture(iconLoadService: loader.Service);
        Assert.IsNull(fixture.Window.RefreshPerformanceRecorder);
        fixture.Field<DispatcherTimer>("_layoutSaveTimer").Interval = TimeSpan.FromHours(1);
        typeof(MainWindow).GetField("_desktopGeometry", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(fixture.Window, new DesktopGeometry([new DesktopMonitorRegion
            {
                DeviceName = "PERFORMANCE-TEST", IsPrimary = true,
                Bounds = new Rect(0, 0, 1920, 1080), WorkArea = new Rect(0, 0, 1920, 1080)
            }]));
        fixture.Window.IconCanvas.Measure(new Size(1920, 1080));
        fixture.Window.IconCanvas.Arrange(new Rect(0, 0, 1920, 1080));
        for (int index = 0; index < count; index++)
            File.WriteAllText(Path.Combine(fixture.UserA, $"A{index:D4}{Extensions[index % Extensions.Length]}"), "fixture");
        fixture.Refresh();
        fixture.WaitForIcons();
        Assert.HasCount(count, fixture.Items);
        Assert.IsTrue(fixture.Layout.ItemIdentities.Values.All(identity => !string.IsNullOrWhiteSpace(identity.FileId)),
            "批量改名测量依赖临时磁盘提供稳定 FileId。");

        foreach (var pair in fixture.Layout.ItemIdentities.Take(count / 4))
        {
            DesktopCategoryDefinition category = fixture.Field<Dictionary<string, DesktopCategoryDefinition>>("_desktopCategories")[pair.Key];
            fixture.Layout.InboxItems.Add(pair.Key, new InboxItemInfo
            {
                Identity = pair.Value,
                DetectedUtc = DateTime.UnixEpoch,
                UpdatedUtc = DateTime.UnixEpoch,
                SuggestedCategoryKey = category.Key,
                SuggestedCategoryName = category.DisplayName,
                SuggestedCategoryOrder = category.Order,
                MatchReason = "扩展名 " + Path.GetExtension(pair.Key),
                Reliability = ClassificationReliability.Reliable,
                ReviewState = InboxReviewState.Deferred
            });
        }

        var samples = new List<RefreshSample>();
        int changeSequence = 0;
        for (int round = -warmups; round < iterations; round++)
        {
            Dictionary<string, FrameworkElement> before = new(fixture.Field<Dictionary<string, FrameworkElement>>("_freeIconVisuals"));
            int cacheVersionCountBefore = fixture.Field<Dictionary<string, int>>("_iconCacheVersions").Count;
            int generationBefore = fixture.Field<int>("_iconVisualGeneration");
            HashSet<string?> fileIds = fixture.Layout.ItemIdentities.Values.Select(identity => identity.FileId).ToHashSet();
            if (scenario == "single-change")
            {
                string path = fixture.Items.OrderBy(pair => pair.Key, StringComparer.Ordinal).First().Value;
                File.AppendAllText(path, ".");
                File.SetLastWriteTimeUtc(path, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(++changeSequence));
            }
            else if (scenario == "batch-rename")
            {
                foreach (var pair in fixture.Items)
                {
                    string name = (pair.Key[0] == 'A' ? "B" : "A") + pair.Key[1..];
                    File.Move(pair.Value, Path.Combine(fixture.UserA, name));
                }
            }

            var recorder = new DesktopRefreshPerformanceRecorder();
            int loadsBefore = loader.LoadCount;
            fixture.Window.RefreshPerformanceRecorder = recorder;
            fixture.Refresh();
            fixture.Window.RefreshPerformanceRecorder = null;
            fixture.WaitForIcons();
            fixture.Field<DispatcherTimer>("_layoutSaveTimer").Stop();
            IReadOnlyList<DesktopRefreshStageSample> stages = recorder.Samples;
            Assert.IsTrue(recorder.Completed, $"{count} items / {scenario} / round {round}: 刷新未正常完成，拒绝使用提前退出的样本。");
            Assert.HasCount(count, fixture.Items);
            Assert.IsTrue(fileIds.SetEquals(fixture.Layout.ItemIdentities.Values.Select(identity => identity.FileId)));
            Assert.HasCount(count / 4, fixture.Layout.InboxItems);
            Assert.IsTrue(fixture.Layout.InboxItems.Values.All(entry => entry.ReviewState == InboxReviewState.Deferred && entry.DetectedUtc == DateTime.UnixEpoch));
            Assert.IsTrue(stages.All(stage => stage.Milliseconds >= 0 && (stage.AllocatedBytes ?? 0) >= 0));
            Assert.HasCount(1, stages.Where(stage => stage.Stage == "scan").ToArray());
            Assert.HasCount(1, stages.Where(stage => stage.Stage == "refresh-total").ToArray());
            Assert.HasCount(1, stages.Where(stage => stage.Stage == "ui-total").ToArray());
            Assert.HasCount(1, stages.Where(stage => stage.Stage == "compare").ToArray());
            Assert.AreEqual(scenario != "unchanged", stages.Any(stage => stage.Stage == "visuals"),
                $"{count} items / {scenario} / round {round}: 无变化必须提前返回；变更场景必须完整完成同步刷新，不能把异常提前退出计为加速。Stages: {string.Join(",", stages.Select(stage => stage.Stage))}");
            if (scenario != "unchanged")
            {
                Assert.IsTrue(stages.Any(stage => stage.Stage == "save-request"));
                foreach (string name in new[] { "targets", "prune", "materialize", "finalize" })
                    Assert.HasCount(1, stages.Where(stage => stage.Stage == "visuals/" + name).ToArray());
            }

            Dictionary<string, FrameworkElement> after = fixture.Field<Dictionary<string, FrameworkElement>>("_freeIconVisuals");
            var previousVisuals = before.Values.ToHashSet();
            int reused = after.Values.Count(previousVisuals.Contains);
            bool resetAllIconCache = fixture.Field<int>("_iconVisualGeneration") != generationBefore;
            // 压力夹具可能超过缓存版本容量，仍须允许正常的全清和重新加载。
            if (scenario == "unchanged" || (scenario == "single-change" && !resetAllIconCache))
            {
                Assert.AreEqual(count, reused, "无变化和普通文件内容变化均应复用已有控件。");
                Assert.AreEqual(0, loader.LoadCount - loadsBefore, "共享类型图标不应重复加载。");
            }
            if (round >= 0)
                samples.Add(new RefreshSample(count, scenario, round, after.Count - reused, reused, before.Count - reused,
                    cacheVersionCountBefore, resetAllIconCache,
                    count - fixture.Layout.FreeIcons.Count, loader.LoadCount - loadsBefore, stages));
        }
        return samples;
    }

    [STATestMethod]
    public void ActualGroupedRefresh_RecordsStagesAndReusesUnaffectedGroupsAndVisibleIcons()
    {
        string? outputDirectory = Environment.GetEnvironmentVariable("DESKTOPORGANIZER_REFRESH_PROFILE_DIR");
        bool export = !string.IsNullOrWhiteSpace(outputDirectory);
        int count = export ? 83 : 12;
        int groupCount = export ? 8 : 3;
        bool observeOnly = export && Environment.GetEnvironmentVariable("DESKTOPORGANIZER_GROUPED_OBSERVE_ONLY") == "1";
        string[] scenarios = ["grouped-unchanged", "single-group-item-replacement", "single-group-item-rename"];
        List<GroupedRefreshSample> samples = scenarios.SelectMany(scenario =>
            MeasureGroupedScenario(count, groupCount, scenario, export ? 3 : 1, export ? 9 : 1, enforceReuse: !observeOnly)).ToList();
        if (export)
        {
            Directory.CreateDirectory(outputDirectory!);
            File.WriteAllText(Path.Combine(outputDirectory!, $"refresh-grouped-{count}.json"), JsonSerializer.Serialize(new
            {
                MeasuredUtc = DateTime.UtcNow,
                Runtime = Environment.Version.ToString(),
                Environment.ProcessorCount,
                Count = count,
                GroupCount = groupCount,
                WarmupsPerScenario = 3,
                ReuseAssertionsEnabled = !observeOnly,
                Profile = "separate fixture per scenario; temporary local files; four extensions; synthetic manual groups; safe mode; no watcher events; controlled frozen bitmap with real queue and UI completion; fixed 1920x1080 geometry; no Show/Loaded; layout and icon completion drained outside recorded refresh stages; deferred persistence excluded",
                IconReuseDefinition = "reference equality of stable groups and materialized IconTag containers intersecting each panel viewport; unmaterialized items and offscreen cache rows excluded",
                IconExtractionDefinition = "ControlledIconLoader.LoadCount delta: actual extraction delegate calls, not application request count",
                ReplacementDefinition = "delete one temporary file, create a differently named replacement and explicitly assign it to the same synthetic manual group before refreshing; total item count remains fixed",
                Samples = samples
            }, new JsonSerializerOptions { WriteIndented = true }));
        }
        foreach (var scenario in samples.GroupBy(sample => sample.Scenario))
        {
            TestContext.WriteLine($"{count} items / {groupCount} groups / {scenario.Key}: total median " +
                $"{Median(scenario.Select(sample => sample.Stages.Single(stage => stage.Stage == "refresh-total").Milliseconds)):F3} ms; " +
                $"UI median {Median(scenario.Select(sample => sample.Stages.Single(stage => stage.Stage == "ui-total").Milliseconds)):F3} ms; " +
                $"groups created/reused {scenario.First().GroupsCreated}/{scenario.First().GroupsReused}; " +
                $"visible icons created/reused {scenario.First().VisibleIconsCreated}/{scenario.First().VisibleIconsReused}; " +
                $"extractions {scenario.First().IconExtractions}");
        }
    }

    private static List<GroupedRefreshSample> MeasureGroupedScenario(
        int count, int groupCount, string scenario, int warmups, int iterations, bool enforceReuse)
    {
        using var loader = new ControlledIconLoader();
        using var fixture = new DesktopPathRefreshTests.Fixture(iconLoadService: loader.Service);
        fixture.Field<DispatcherTimer>("_layoutSaveTimer").Interval = TimeSpan.FromHours(1);
        fixture.Set("_desktopGeometry", new DesktopGeometry([new DesktopMonitorRegion
        {
            DeviceName = "GROUPED-PERFORMANCE-TEST", IsPrimary = true,
            Bounds = new Rect(0, 0, 1920, 1080), WorkArea = new Rect(0, 0, 1920, 1080)
        }]));
        for (int index = 0; index < groupCount; index++)
            fixture.Layout.Groups.Add(new GroupInfo
            {
                Id = $"performance-group-{index}", Name = $"Synthetic group {index}",
                X = 20 + index % 4 * 470, Y = 20 + index / 4 * 500,
                Width = 440, Height = 420, IsSizeLocked = true, IsCollapsed = false
            });
        for (int index = 0; index < count; index++)
        {
            string name = $"A{index:D4}{Extensions[index % Extensions.Length]}";
            File.WriteAllText(Path.Combine(fixture.UserA, name), "fixture");
            fixture.Layout.Groups[index % groupCount].ItemNames.Add(name);
        }
        fixture.Refresh();
        CompleteGroupedLayoutAndIcons(fixture);
        Assert.HasCount(count, fixture.Items);
        Assert.IsGreaterThan(0, loader.LoadCount, "夹具必须真实经过受控图标提取和 UI 回填。");
        GroupInfo changedGroup = fixture.Layout.Groups[0];
        string changedName = changedGroup.ItemNames[0];
        var samples = new List<GroupedRefreshSample>();
        for (int round = -warmups; round < iterations; round++)
        {
            var beforeGroups = new Dictionary<string, FrameworkElement>(
                fixture.Field<Dictionary<string, FrameworkElement>>("_groupVisuals"));
            Dictionary<string, Dictionary<string, FrameworkElement>> beforeIcons = VisibleGroupIcons(fixture);
            string? renamedFileId = null;
            string? replacementName = null;
            if (scenario != "grouped-unchanged")
            {
                replacementName = $"changed-{round + warmups:D4}{Path.GetExtension(changedName)}";
                string previousPath = Path.Combine(fixture.UserA, changedName);
                string replacementPath = Path.Combine(fixture.UserA, replacementName);
                if (scenario == "single-group-item-replacement")
                {
                    File.Delete(previousPath);
                    File.WriteAllText(replacementPath, "replacement fixture");
                    changedGroup.ItemNames.Remove(changedName);
                    changedGroup.ItemNames.Add(replacementName);
                }
                else
                {
                    renamedFileId = fixture.Layout.ItemIdentities[changedName].FileId;
                    Assert.IsFalse(string.IsNullOrWhiteSpace(renamedFileId), "改名测量依赖临时磁盘的稳定 FileId。");
                    File.Move(previousPath, replacementPath);
                }
                changedName = replacementName;
            }

            var recorder = new DesktopRefreshPerformanceRecorder();
            int extractionsBefore = loader.LoadCount;
            fixture.Window.RefreshPerformanceRecorder = recorder;
            fixture.Refresh();
            fixture.Window.RefreshPerformanceRecorder = null;
            CompleteGroupedLayoutAndIcons(fixture);
            Assert.IsTrue(recorder.Completed, $"{scenario} / round {round}: 提前退出不得计为性能样本。");
            Assert.HasCount(count, fixture.Items);
            Assert.HasCount(groupCount, fixture.Layout.Groups);
            Assert.HasCount(count, fixture.Layout.Groups.SelectMany(group => group.ItemNames).ToArray());
            if (replacementName != null)
            {
                Assert.IsTrue(changedGroup.ItemNames.Contains(replacementName), "变更必须落在原目标组。");
                if (renamedFileId != null)
                    Assert.AreEqual(renamedFileId, fixture.Layout.ItemIdentities[replacementName].FileId);
            }
            foreach (string stageName in new[] { "scan", "refresh-total", "ui-total", "compare" })
                Assert.HasCount(1, recorder.Samples.Where(stage => stage.Stage == stageName).ToArray());
            Assert.AreEqual(scenario != "grouped-unchanged", recorder.Samples.Any(stage => stage.Stage == "visuals"));
            Assert.IsTrue(recorder.Samples.All(stage => stage.Milliseconds >= 0 && (stage.AllocatedBytes ?? 0) >= 0));
            if (scenario != "grouped-unchanged")
            {
                foreach (string stageName in new[] { "targets", "prune", "materialize", "finalize" })
                    Assert.HasCount(1, recorder.Samples.Where(stage => stage.Stage == "visuals/" + stageName).ToArray());
                Assert.IsTrue(recorder.Samples.Any(stage => stage.Stage == "save-request"));
            }

            Dictionary<string, FrameworkElement> afterGroups = fixture.Field<Dictionary<string, FrameworkElement>>("_groupVisuals");
            Dictionary<string, Dictionary<string, FrameworkElement>> afterIcons = VisibleGroupIcons(fixture);
            var groupSamples = new List<GroupReuseSample>();
            foreach (GroupInfo group in fixture.Layout.Groups)
            {
                bool expectedChange = scenario != "grouped-unchanged" && group.Id == changedGroup.Id;
                bool reusedGroup = ReferenceEquals(beforeGroups[group.Id], afterGroups[group.Id]);
                if (enforceReuse)
                    Assert.AreEqual(!expectedChange, reusedGroup, $"{scenario}: 只有目标组应重建，组 {group.Id}。");
                Dictionary<string, FrameworkElement> before = beforeIcons[group.Id];
                Dictionary<string, FrameworkElement> after = afterIcons[group.Id];
                int reusedIcons = after.Count(pair => before.TryGetValue(pair.Key, out FrameworkElement? previous) &&
                    ReferenceEquals(previous, pair.Value));
                if (!expectedChange && (enforceReuse || reusedGroup))
                {
                    Assert.AreEqual(before.Count, after.Count, "未变化组的可见图标集合应保持不变。");
                    Assert.AreEqual(before.Count, reusedIcons, "未变化组应复用全部实际可见图标控件。");
                }
                groupSamples.Add(new GroupReuseSample(group.Id, expectedChange, reusedGroup,
                    before.Count, after.Count, after.Count - reusedIcons, reusedIcons, before.Count - reusedIcons));
            }
            if (enforceReuse)
                Assert.AreEqual(0, loader.LoadCount - extractionsBefore, "扩展名不变时应复用已完成的共享图标提取。");
            if (round >= 0)
                samples.Add(new GroupedRefreshSample(count, groupCount, scenario, round,
                    groupSamples.Count(group => !group.GroupReused), groupSamples.Count(group => group.GroupReused),
                    groupSamples.Sum(group => group.VisibleIconsCreated), groupSamples.Sum(group => group.VisibleIconsReused),
                    groupSamples.Sum(group => group.VisibleIconsRemoved), loader.LoadCount - extractionsBefore,
                    groupSamples, recorder.Samples));
        }
        return samples;
    }

    private static void CompleteGroupedLayoutAndIcons(DesktopPathRefreshTests.Fixture fixture)
    {
        fixture.Window.IconCanvas.Measure(new Size(1920, 1080));
        fixture.Window.IconCanvas.Arrange(new Rect(0, 0, 1920, 1080));
        fixture.Window.IconCanvas.UpdateLayout();
        fixture.WaitForIcons();
        fixture.Field<DispatcherTimer>("_layoutSaveTimer").Stop();
    }

    private static Dictionary<string, Dictionary<string, FrameworkElement>> VisibleGroupIcons(DesktopPathRefreshTests.Fixture fixture)
    {
        var result = new Dictionary<string, Dictionary<string, FrameworkElement>>();
        foreach (var pair in fixture.Field<Dictionary<string, VirtualizingGroupPanel>>("_groupItemPanels"))
        {
            VirtualizingGroupPanel panel = pair.Value;
            Assert.IsTrue(panel.IsStable, "只比较已完成布局的稳定组。");
            var viewport = new Rect(0, 0, panel.ViewportWidth, panel.ViewportHeight);
            var icons = new Dictionary<string, FrameworkElement>();
            foreach (FrameworkElement visual in panel.Children.OfType<FrameworkElement>())
            {
                if (visual.Tag is not IconTag tag || visual.Visibility != Visibility.Visible ||
                    !visual.TransformToAncestor(panel).TransformBounds(new Rect(visual.RenderSize)).IntersectsWith(viewport))
                    continue;
                Image image = ((Grid)((StackPanel)((Border)visual).Child).Children[0]).Children.OfType<Image>().Single();
                Assert.IsInstanceOfType<BitmapSource>(image.Source, "实际可见图标必须完成受控位图回填。");
                Assert.IsTrue(((BitmapSource)image.Source).IsFrozen);
                icons.Add(tag.DisplayName, visual);
            }
            Assert.IsGreaterThan(0, icons.Count, "组内必须实际物化可见图标，不能用空集合证明复用。");
            result.Add(pair.Key, icons);
        }
        return result;
    }

    private sealed record GroupedRefreshSample(int Count, int GroupCount, string Scenario, int Iteration,
        int GroupsCreated, int GroupsReused, int VisibleIconsCreated, int VisibleIconsReused, int VisibleIconsRemoved,
        int IconExtractions, IReadOnlyList<GroupReuseSample> Groups, IReadOnlyList<DesktopRefreshStageSample> Stages);

    private sealed record GroupReuseSample(string GroupId, bool ExpectedChange, bool GroupReused,
        int VisibleIconsBefore, int VisibleIconsAfter, int VisibleIconsCreated, int VisibleIconsReused, int VisibleIconsRemoved);

    private static DesktopRefreshStageSample Stage(RefreshSample sample, string name) => sample.Stages.Single(stage => stage.Stage == name);
    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = values.Order().ToArray();
        return sorted[sorted.Length / 2];
    }

    private sealed record RefreshSample(int Count, string Scenario, int Iteration, int Created, int Reused, int Removed,
        int CacheVersionCountBefore, bool ResetAllIconCache, int TemporaryOverflowPositions, int IconLoads,
        IReadOnlyList<DesktopRefreshStageSample> Stages);
}

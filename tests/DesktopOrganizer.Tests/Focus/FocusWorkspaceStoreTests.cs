using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FocusWorkspaceStoreTests
{
    [TestMethod]
    public void MissingFiles_LoadsDefaultsWithoutCreatingFiles()
    {
        using var temporary = new TemporaryRoot();
        var loaded = new FocusWorkspaceStore(temporary.Path).Load();
        Assert.IsFalse(loaded.IsWriteProtected);
        Assert.IsNull(loaded.Warning);
        Assert.AreEqual(0L, loaded.State.Revision);
        CollectionAssert.AreEqual(new[] { 25, 45 }, loaded.State.Presets.Select(preset => preset.FocusMinutes).ToArray());
        Assert.IsTrue(loaded.State.Presets.All(preset => preset.IsBuiltIn && preset.RestMinutes == 5));
        Assert.IsFalse(Directory.Exists(temporary.Path));
    }

    [TestMethod]
    public void State_RoundTripsTasksSettingsAndCopiesInputAndOutputArrays()
    {
        using var temporary = new TemporaryRoot();
        var store = new FocusWorkspaceStore(temporary.Path);
        var loaded = store.Load();
        var task = new FocusTaskItem("task", "原始标题", false, Start);
        var next = loaded.State with
        {
            Revision = 1, Tasks = [task], SelectedTaskId = task.Id, FocusMinutes = 60,
            RestMinutes = 10, FocusSound = FocusSoundKind.WoodTap,
        };
        store.SaveState(next);
        next.Tasks[0] = task with { Title = "外部输入变更" };
        var snapshot = store.Load();
        snapshot.State.Tasks[0] = task with { Title = "外部输出变更" };
        Assert.AreEqual("原始标题", store.Load().State.Tasks[0].Title);
        var reloaded = new FocusWorkspaceStore(temporary.Path).Load();
        Assert.AreEqual("task", reloaded.State.SelectedTaskId);
        Assert.AreEqual(60, reloaded.State.FocusMinutes);
        Assert.AreEqual(FocusSoundKind.WoodTap, reloaded.State.FocusSound);
    }

    [TestMethod]
    public void MemoryStore_CopiesArraysAndRejectsStaleRevision()
    {
        var store = new MemoryFocusWorkspaceStore();
        var state = store.Load().State with { Revision = 1 };
        store.SaveState(state);
        state.Presets[0] = state.Presets[0] with { Name = "外部修改" };
        Assert.AreEqual("25 / 5", store.Load().State.Presets[0].Name);
        Assert.ThrowsExactly<InvalidDataException>(() => store.SaveState(state));
        var record = Record("one", Start);
        store.AppendHistory([record, record]);
        Assert.AreEqual(1, store.ReadHistory().Total);
        Assert.ThrowsExactly<InvalidDataException>(() => store.AppendHistory([record with { FocusedTicks = 1 }]));
    }

    [TestMethod]
    [DataRow("{broken")]
    [DataRow("null")]
    [DataRow("[]")]
    [DataRow("{\"Version\":2}")]
    [DataRow("{\"Version\":\"1\"}")]
    [DataRow("{\"Version\":1}")]
    public void BadState_IsProtectedAndPreserved(string original)
    {
        using var temporary = new TemporaryRoot();
        temporary.Write("state.json", original);
        var store = new FocusWorkspaceStore(temporary.Path);
        var loaded = store.Load();
        Assert.IsTrue(loaded.IsWriteProtected);
        Assert.IsFalse(string.IsNullOrWhiteSpace(loaded.Warning));
        Assert.ThrowsExactly<InvalidDataException>(() => store.SaveState(loaded.State with { Revision = 1 }));
        Assert.ThrowsExactly<InvalidDataException>(() => store.SaveCheckpoint(FocusCheckpoint.Empty with { Revision = 1 }));
        Assert.AreEqual(original, File.ReadAllText(temporary.File("state.json")));
        Assert.IsFalse(File.Exists(temporary.File("state.json.bak")));
    }

    [TestMethod]
    [DataRow("FocusMinutes", "0")]
    [DataRow("RestMinutes", "181")]
    [DataRow("FocusSound", "99")]
    [DataRow("Revision", "-1")]
    [DataRow("Tasks", "null")]
    [DataRow("SelectedTaskId", "\"missing\"")]
    public void IllegalStateFields_ProtectExistingFile(string field, string value)
    {
        using var temporary = new TemporaryRoot();
        var node = JsonSerializer.SerializeToNode(FocusWorkspaceState.CreateDefault())!;
        node[field] = JsonNode.Parse(value);
        temporary.Write("state.json", node.ToJsonString());
        Assert.IsTrue(new FocusWorkspaceStore(temporary.Path).Load().IsWriteProtected);
    }

    [TestMethod]
    public void InvalidTaskDatesAndDuplicateIds_AreRejectedBeforeWriting()
    {
        using var temporary = new TemporaryRoot();
        var store = new FocusWorkspaceStore(temporary.Path);
        var state = store.Load().State;
        var task = new FocusTaskItem("a", "任务", false, Start);
        Assert.ThrowsExactly<InvalidDataException>(() => store.SaveState(state with { Revision = 1, Tasks = [task, task] }));
        Assert.ThrowsExactly<InvalidDataException>(() => store.SaveState(state with
        {
            Revision = 1, Tasks = [task with { IsCompleted = true, CompletedUtc = Start.AddSeconds(-1) }],
        }));
        Assert.IsFalse(File.Exists(temporary.File("state.json")));
    }

    [TestMethod]
    public void FailedAtomicReplace_PreservesOriginalAndCanRetry()
    {
        using var temporary = new TemporaryRoot();
        var fail = false;
        var store = new FocusWorkspaceStore(temporary.Path, _ => { if (fail) throw new IOException("injected failure"); });
        var state = store.Load().State;
        store.SaveState(state with { Revision = 1 });
        var original = File.ReadAllBytes(temporary.File("state.json"));
        fail = true;
        Assert.ThrowsExactly<IOException>(() => store.SaveState(state with { Revision = 2, FocusMinutes = 90 }));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(temporary.File("state.json")));
        Assert.AreEqual(0, Directory.GetFiles(temporary.Path, "*.tmp").Length);
        fail = false;
        store.SaveState(state with { Revision = 2, FocusMinutes = 90 });
        Assert.AreEqual(90, new FocusWorkspaceStore(temporary.Path).Load().State.FocusMinutes);
    }

    [TestMethod]
    public void TwoInstances_RejectLateStateAndCheckpointWrites()
    {
        using var temporary = new TemporaryRoot();
        var first = new FocusWorkspaceStore(temporary.Path);
        var second = new FocusWorkspaceStore(temporary.Path);
        var baseline = first.Load();
        second.Load();
        first.SaveState(baseline.State with { Revision = 1, FocusMinutes = 45 });
        Assert.ThrowsExactly<IOException>(() => second.SaveState(baseline.State with { Revision = 1, FocusMinutes = 60 }));
        first.SaveCheckpoint(FocusCheckpoint.Empty with { Revision = 1 });
        Assert.ThrowsExactly<IOException>(() => second.SaveCheckpoint(FocusCheckpoint.Empty with { Revision = 1 }));
        Assert.AreEqual(45, second.Load().State.FocusMinutes);
        second.SaveState(second.Load().State with { Revision = 2, FocusMinutes = 60 });
        Assert.ThrowsExactly<IOException>(() => first.SaveState(baseline.State with { Revision = 2 }));
    }

    [TestMethod]
    public void ExternalSameRevisionReplacement_RejectsOverwrite()
    {
        using var temporary = new TemporaryRoot();
        var store = new FocusWorkspaceStore(temporary.Path);
        var initial = store.Load().State;
        store.SaveState(initial with { Revision = 1 });
        temporary.Write("state.json", JsonSerializer.Serialize(initial with { Revision = 1, FocusMinutes = 99 }));
        Assert.ThrowsExactly<IOException>(() => store.SaveState(initial with { Revision = 2 }));
        Assert.AreEqual(99, new FocusWorkspaceStore(temporary.Path).Load().State.FocusMinutes);
    }

    [TestMethod]
    public void ExternalReplacementAfterRevisionCheck_IsDetectedBeforeAtomicReplace()
    {
        using var temporary = new TemporaryRoot();
        var replaceExternally = false;
        var external = FocusWorkspaceState.CreateDefault() with { Revision = 1, FocusMinutes = 99 };
        var store = new FocusWorkspaceStore(temporary.Path, path =>
        {
            if (replaceExternally) File.WriteAllText(path, JsonSerializer.Serialize(external));
        });
        var initial = store.Load().State;
        store.SaveState(initial with { Revision = 1 });
        replaceExternally = true;
        Assert.ThrowsExactly<IOException>(() => store.SaveState(initial with { Revision = 2, FocusMinutes = 45 }));
        var actual = new FocusWorkspaceStore(temporary.Path).Load().State;
        Assert.AreEqual(1L, actual.Revision);
        Assert.AreEqual(99, actual.FocusMinutes);
        Assert.IsFalse(File.Exists(temporary.File("state.json.bak")));
        Assert.AreEqual(0, Directory.GetFiles(temporary.Path, "*.tmp").Length);
    }

    [TestMethod]
    public void ExternalCheckpointReplacementAfterRevisionCheck_IsDetectedBeforeAtomicReplace()
    {
        using var temporary = new TemporaryRoot();
        var replaceExternally = false;
        var external = new FocusCheckpoint { Revision = 1, PendingRecords = [Record("external", Start)] };
        var store = new FocusWorkspaceStore(temporary.Path, path =>
        {
            if (replaceExternally && System.IO.Path.GetFileName(path) == "checkpoint.json")
                File.WriteAllText(path, JsonSerializer.Serialize(external));
        });
        store.SaveState(store.Load().State with { Revision = 1 });
        store.SaveCheckpoint(FocusCheckpoint.Empty with { Revision = 1 });
        replaceExternally = true;
        Assert.ThrowsExactly<IOException>(() => store.SaveCheckpoint(FocusCheckpoint.Empty with { Revision = 2 }));
        var actual = new FocusWorkspaceStore(temporary.Path).Load().Checkpoint;
        Assert.AreEqual(1L, actual.Revision);
        Assert.AreEqual("external", actual.PendingRecords.Single().Id);
        Assert.IsFalse(File.Exists(temporary.File("checkpoint.json.bak")));
    }

    [TestMethod]
    public void Checkpoint_RepeatedWritesRoundTripAndBackupsAreBounded()
    {
        using var temporary = new TemporaryRoot();
        var store = new FocusWorkspaceStore(temporary.Path);
        store.SaveState(store.Load().State with { Revision = 1 });
        var active = new FocusActiveSession("round", "task", "标题快照", Start, new(2026, 10, 25),
            TimeSpan.FromHours(8), 25, 0, Start);
        for (var revision = 1; revision <= 8; revision++)
            store.SaveCheckpoint(new() { Revision = revision, Active = active with { FocusedTicks = revision, UpdatedUtc = Start.AddSeconds(revision) } });
        var checkpoint = new FocusWorkspaceStore(temporary.Path).Load().Checkpoint;
        Assert.AreEqual(8L, checkpoint.Revision);
        Assert.AreEqual(8L, checkpoint.Active!.FocusedTicks);
        var records = new[] { Record("finished", Start) };
        store.SaveCheckpoint(new() { Revision = 9, PendingRecords = records });
        records[0] = records[0] with { TaskTitle = "外部修改" };
        Assert.AreEqual("标题", store.Load().Checkpoint.PendingRecords[0].TaskTitle);
        Assert.AreEqual(1, Directory.GetFiles(temporary.Path, "checkpoint.json.bak").Length);
        Assert.AreEqual(3, Directory.GetFiles(temporary.Path).Length);
        Assert.AreEqual(8L, JsonSerializer.Deserialize<FocusCheckpoint>(File.ReadAllText(temporary.File("checkpoint.json.bak")))!.Revision);
    }

    [TestMethod]
    public void BadCheckpointOrMissingPrimaryWithBackup_ProtectsAllState()
    {
        using var temporary = new TemporaryRoot();
        temporary.Write("checkpoint.json", "{\"Version\":42}");
        var store = new FocusWorkspaceStore(temporary.Path);
        Assert.IsTrue(store.Load().IsWriteProtected);
        Assert.ThrowsExactly<InvalidDataException>(() => store.AppendHistory([Record("a", Start)]));
        File.Delete(temporary.File("checkpoint.json"));
        temporary.Write("state.json.bak", JsonSerializer.Serialize(FocusWorkspaceState.CreateDefault()));
        Assert.IsTrue(store.Load().IsWriteProtected);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task InterruptedCheckpointReplace_SettlesExactRecordOnceAcrossRestarts(bool alreadyInHistory)
    {
        using var temporary = new TemporaryRoot();
        var (backup, candidate) = InterruptedCheckpoints();
        var record = candidate.PendingRecords.Single();
        var existing = Record("older", Start.AddDays(-1));
        var store = new FocusWorkspaceStore(temporary.Path);
        store.SaveState(FocusWorkspaceState.CreateDefault() with { Revision = 1 });
        store.AppendHistory(alreadyInHistory ? [existing, record] : [existing]);
        temporary.Write("checkpoint.json.bak", JsonSerializer.Serialize(backup));
        temporary.Write(CandidateFile, JsonSerializer.Serialize(candidate));

        var loaded = store.Load();
        Assert.IsFalse(loaded.IsWriteProtected, loaded.Warning);
        Assert.AreEqual(832L, loaded.Checkpoint.Revision);
        Assert.AreEqual(record, loaded.Checkpoint.PendingRecords.Single());
        Assert.IsTrue(File.Exists(temporary.File("checkpoint.json")));

        for (int startup = 0; startup < 2; startup++)
        {
            var reopened = new FocusWorkspaceStore(temporary.Path);
            var controller = new FocusWorkspaceController(new FocusCountdown(), reopened);
            await controller.InitializeAsync();
            await controller.FlushAsync();
            Assert.IsFalse(controller.IsWriteProtected);
            Assert.IsNull(controller.Error);
            CollectionAssert.AreEqual(new[] { record, existing }, (await controller.ReadHistoryAsync()).Rows);
            var settled = reopened.Load().Checkpoint;
            Assert.IsNull(settled.Active);
            Assert.AreEqual(0, settled.PendingRecords.Length);
        }
    }

    [TestMethod]
    [DataRow("backup-only")]
    [DataRow("foreign-name")]
    [DataRow("two-candidates")]
    [DataRow("corrupt-candidate")]
    [DataRow("missing-outcome")]
    [DataRow("bad-state")]
    [DataRow("missing-state")]
    [DataRow("revision-gap")]
    [DataRow("different-round")]
    [DataRow("changed-task")]
    [DataRow("lost-progress")]
    [DataRow("earlier-end")]
    [DataRow("history-conflict")]
    public void InterruptedCheckpointReplace_AmbiguousEvidenceIsPreserved(string scenario)
    {
        using var temporary = new TemporaryRoot();
        var (backup, candidate) = InterruptedCheckpoints();
        var record = candidate.PendingRecords.Single();
        var store = new FocusWorkspaceStore(temporary.Path);
        if (scenario != "missing-state") store.SaveState(FocusWorkspaceState.CreateDefault() with { Revision = 1 });
        if (scenario == "bad-state") temporary.Write("state.json", "{");
        if (scenario == "history-conflict") store.AppendHistory([record with { FocusedTicks = 1 }]);
        temporary.Write("checkpoint.json.bak", JsonSerializer.Serialize(backup));
        var altered = scenario switch
        {
            "revision-gap" => candidate with { Revision = 833 },
            "different-round" => candidate with { PendingRecords = [record with { Id = "other" }] },
            "changed-task" => candidate with { PendingRecords = [record with { TaskTitle = "另一快照" }] },
            "lost-progress" => candidate with { PendingRecords = [record with { FocusedTicks = 1 }] },
            "earlier-end" => candidate with { PendingRecords = [record with { EndedUtc = Start.AddSeconds(410) }] },
            _ => candidate,
        };
        if (scenario != "backup-only")
        {
            var name = scenario == "foreign-name" ? ".checkpoint.json.manual.tmp" : CandidateFile;
            var document = JsonSerializer.SerializeToNode(altered)!;
            if (scenario == "missing-outcome") document["PendingRecords"]![0]!.AsObject().Remove("Outcome");
            temporary.Write(name, scenario == "corrupt-candidate" ? "{" : document.ToJsonString());
        }
        if (scenario == "two-candidates")
            temporary.Write(".checkpoint.json.55555555555555555555555555555555.tmp", JsonSerializer.Serialize(candidate));
        string[] Snapshot() => Directory.GetFiles(temporary.Path, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).Select(path => path + "\n" + File.ReadAllText(path)).ToArray();

        var before = Snapshot();
        Assert.IsTrue(store.Load().IsWriteProtected);
        Assert.ThrowsExactly<InvalidDataException>(() => store.SaveCheckpoint(FocusCheckpoint.Empty with { Revision = 1 }));
        CollectionAssert.AreEqual(before, Snapshot());
    }

    [TestMethod]
    [DataRow("checkpoint.json.bak")]
    [DataRow(CandidateFile)]
    public void InterruptedCheckpointReplace_ChangedInputBeforePromotionIsPreserved(string changed)
    {
        using var temporary = new TemporaryRoot();
        var (backup, candidate) = InterruptedCheckpoints();
        new FocusWorkspaceStore(temporary.Path).SaveState(FocusWorkspaceState.CreateDefault() with { Revision = 1 });
        temporary.Write("checkpoint.json.bak", JsonSerializer.Serialize(backup));
        temporary.Write(CandidateFile, JsonSerializer.Serialize(candidate));
        var store = new FocusWorkspaceStore(temporary.Path, _ => temporary.Write(changed, "external change"));

        Assert.IsTrue(store.Load().IsWriteProtected);
        Assert.IsFalse(File.Exists(temporary.File("checkpoint.json")));
        Assert.AreEqual("external change", File.ReadAllText(temporary.File(changed)));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void InterruptedCheckpointReplace_NeverOverwritesAnExistingPrimary(bool invalid)
    {
        using var temporary = new TemporaryRoot();
        var (backup, candidate) = InterruptedCheckpoints();
        var store = new FocusWorkspaceStore(temporary.Path);
        store.SaveState(FocusWorkspaceState.CreateDefault() with { Revision = 1 });
        temporary.Write("checkpoint.json.bak", JsonSerializer.Serialize(backup));
        temporary.Write(CandidateFile, JsonSerializer.Serialize(candidate));
        var primary = invalid ? "{" : JsonSerializer.Serialize(FocusCheckpoint.Empty with { Revision = 840 });
        temporary.Write("checkpoint.json", primary);

        var loaded = store.Load();
        Assert.AreEqual(invalid, loaded.IsWriteProtected);
        if (!invalid) Assert.AreEqual(840L, loaded.Checkpoint.Revision);
        Assert.AreEqual(primary, File.ReadAllText(temporary.File("checkpoint.json")));
    }

    [TestMethod]
    public void DirectoryOccupyingDataFile_ProducesProtectionWithoutDeletingIt()
    {
        using var temporary = new TemporaryRoot();
        Directory.CreateDirectory(temporary.File("state.json"));
        var store = new FocusWorkspaceStore(temporary.Path);
        Assert.IsTrue(store.Load().IsWriteProtected);
        Assert.IsTrue(Directory.Exists(temporary.File("state.json")));
    }

    [TestMethod]
    public void UnreadableState_IsProtectedRatherThanAssumedEmpty()
    {
        using var temporary = new TemporaryRoot();
        temporary.Write("state.json", JsonSerializer.Serialize(FocusWorkspaceState.CreateDefault()));
        using (var locked = new FileStream(temporary.File("state.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var store = new FocusWorkspaceStore(temporary.Path);
            Assert.IsTrue(store.Load().IsWriteProtected);
            Assert.ThrowsExactly<InvalidDataException>(() => store.SaveState(FocusWorkspaceState.CreateDefault() with { Revision = 1 }));
        }
        Assert.IsFalse(new FocusWorkspaceStore(temporary.Path).Load().IsWriteProtected);
    }

    [TestMethod]
    public void MissingStateWithActiveCheckpoint_ProtectsRecoveryEvidence()
    {
        using var temporary = new TemporaryRoot();
        var active = new FocusActiveSession("round", null, null, Start, new(2026, 10, 25), TimeSpan.FromHours(8), 25, 10, Start);
        temporary.Write("checkpoint.json", JsonSerializer.Serialize(new FocusCheckpoint { Revision = 1, Active = active }));
        var loaded = new FocusWorkspaceStore(temporary.Path).Load();
        Assert.IsTrue(loaded.IsWriteProtected);
        Assert.AreEqual("round", loaded.Checkpoint.Active!.Id);
        Assert.IsFalse(File.Exists(temporary.File("state.json")));
    }

    [TestMethod]
    public void History_CrossMonthPagingAndLocalDateRangeAndIdempotency()
    {
        using var temporary = new TemporaryRoot();
        var store = new FocusWorkspaceStore(temporary.Path);
        var records = Enumerable.Range(0, 65).Select(index => Record("round-" + index, Start.AddDays(-index))).ToArray();
        store.AppendHistory(records);
        store.AppendHistory(records);
        var first = store.ReadHistory();
        Assert.AreEqual(65, first.Total);
        Assert.AreEqual(50, first.Rows.Length);
        Assert.AreEqual("round-0", first.Rows[0].Id);
        Assert.AreEqual(15, store.ReadHistory(skip: 50).Rows.Length);
        var range = store.ReadHistory(new(2026, 10, 20), new(2026, 10, 25));
        Assert.AreEqual(6, range.Total);
        Assert.AreEqual(3, Directory.GetFiles(temporary.File("history"), "*.json").Length);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => store.ReadHistory(take: 51));
    }

    [TestMethod]
    public void History_ConflictingIdEvenAcrossMonths_DoesNotOverwriteOriginal()
    {
        using var temporary = new TemporaryRoot();
        var store = new FocusWorkspaceStore(temporary.Path);
        var record = Record("same", Start);
        store.AppendHistory([record]);
        var original = File.ReadAllBytes(temporary.File("history/2026-10.json"));
        Assert.ThrowsExactly<InvalidDataException>(() => store.AppendHistory([Record("same", Start.AddMonths(-1))]));
        Assert.ThrowsExactly<InvalidDataException>(() => store.AppendHistory([record with { FocusedTicks = 1 }]));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(temporary.File("history/2026-10.json")));
        Assert.AreEqual(1, store.ReadHistory().Total);
    }

    [TestMethod]
    [DataRow("{broken")]
    [DataRow("{\"Version\":2,\"Records\":[]}")]
    [DataRow("{\"Version\":1,\"Records\":null}")]
    public void History_BadMonthIsNotZeroAndCannotBeOverwritten(string original)
    {
        using var temporary = new TemporaryRoot();
        temporary.Write("history/2026-10.json", original);
        var store = new FocusWorkspaceStore(temporary.Path);
        Assert.ThrowsExactly<InvalidDataException>(() => store.ReadHistory());
        Assert.ThrowsExactly<InvalidDataException>(() => store.AppendHistory([Record("a", Start)]));
        Assert.AreEqual(original, File.ReadAllText(temporary.File("history/2026-10.json")));
        Assert.AreEqual(0, store.ReadHistory(new(2026, 9, 1), new(2026, 9, 30)).Total);
    }

    [TestMethod]
    public void History_FailedWriteCanRetryWithoutDoubleCountingAndOneBackupPerMonth()
    {
        using var temporary = new TemporaryRoot();
        var fail = false;
        var store = new FocusWorkspaceStore(temporary.Path, _ => { if (fail) throw new IOException("injected failure"); });
        store.AppendHistory([Record("first", Start)]);
        var original = File.ReadAllBytes(temporary.File("history/2026-10.json"));
        fail = true;
        Assert.ThrowsExactly<IOException>(() => store.AppendHistory([Record("second", Start)]));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(temporary.File("history/2026-10.json")));
        fail = false;
        store.AppendHistory([Record("first", Start), Record("second", Start)]);
        store.AppendHistory([Record("third", Start)]);
        Assert.AreEqual(3, store.ReadHistory().Total);
        Assert.AreEqual(2, Directory.GetFiles(temporary.File("history")).Length);
    }

    [TestMethod]
    public void History_UsesStartedLocalDateAcrossMidnight()
    {
        using var temporary = new TemporaryRoot();
        var store = new FocusWorkspaceStore(temporary.Path);
        var started = new DateTimeOffset(2026, 10, 31, 15, 55, 0, TimeSpan.Zero);
        store.AppendHistory([Record("midnight", started) with { EndedUtc = started.AddMinutes(25) }]);
        Assert.AreEqual(1, store.ReadHistory(new(2026, 10, 31), new(2026, 10, 31)).Total);
        Assert.AreEqual(0, store.ReadHistory(new(2026, 11, 1), new(2026, 11, 1)).Total);
        Assert.IsTrue(File.Exists(temporary.File("history/2026-10.json")));
    }

    private static readonly DateTimeOffset Start = new(2026, 10, 25, 2, 0, 0, TimeSpan.Zero);

    private const string CandidateFile = ".checkpoint.json.22222222222222222222222222222222.tmp";

    private static (FocusCheckpoint Backup, FocusCheckpoint Candidate) InterruptedCheckpoints()
    {
        var active = new FocusActiveSession("round", "task", "标题", Start, new(2026, 10, 25),
            TimeSpan.FromHours(8), 45, TimeSpan.FromSeconds(422).Ticks, Start.AddSeconds(422));
        var stopped = new FocusSessionRecord("round", "task", "标题", Start, new(2026, 10, 25),
            TimeSpan.FromHours(8), Start.AddSeconds(441), 45, TimeSpan.FromSeconds(441).Ticks, FocusSessionOutcome.Interrupted);
        return (new() { Revision = 831, Active = active }, new() { Revision = 832, PendingRecords = [stopped] });
    }

    private static FocusSessionRecord Record(string id, DateTimeOffset started) => new(id, "task", "标题", started,
        DateOnly.FromDateTime(started.ToOffset(TimeSpan.FromHours(8)).DateTime), TimeSpan.FromHours(8),
        started.AddMinutes(25), 25, TimeSpan.FromMinutes(25).Ticks, FocusSessionOutcome.Completed);

    private sealed class TemporaryRoot : IDisposable
    {
        private readonly string _parent = System.IO.Path.GetFullPath(System.IO.Path.GetTempPath());
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DesktopOrganizer-FocusStoreTests-" + Guid.NewGuid().ToString("N"));
        public string File(string relative) => System.IO.Path.Combine(Path, relative);
        public void Write(string relative, string content)
        {
            var file = File(relative);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            System.IO.File.WriteAllText(file, content);
        }

        public void Dispose()
        {
            var full = System.IO.Path.GetFullPath(Path);
            if (!string.Equals(System.IO.Path.GetDirectoryName(full)?.TrimEnd('\\', '/'), _parent.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) ||
                !System.IO.Path.GetFileName(full).StartsWith("DesktopOrganizer-FocusStoreTests-", StringComparison.Ordinal))
                throw new InvalidOperationException("拒绝清理临时测试目录之外的路径。");
            if (Directory.Exists(full)) Directory.Delete(full, true);
        }
    }
}

using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StudyReminderChoiceStoreTests
{
    private static readonly DateOnly Day = new(2026, 11, 24);
    private static readonly StudyBlock English = new("one", "英语听力", 1200, 25);
    private static readonly StudyBlock Rest = new("two", "休息", 1225, 5, true);
    private static readonly StudyReminderDecisions Choices = new(Day, [English], Rest,
        new DateTimeOffset(2026, 11, 24, 20, 32, 0, TimeSpan.FromHours(8)));

    [TestMethod]
    public void MemoryStore_RoundTripsChoicesWithoutSharingMutableArrays()
    {
        var store = new StudyReminderChoiceStore(null);
        Assert.IsNull(store.Load());
        store.Save(Choices);
        var copy = store.Load()!;
        copy.Dismissed[0] = Rest;
        Assert.AreEqual(English, store.Load()!.Dismissed.Single());
        Assert.IsNull(new StudyReminderChoiceStore(null).Load());
    }

    [TestMethod]
    public void DiskStore_RestoresBothActionsAndRetainsOneDayOnly()
    {
        using var folder = new ChoiceFolder();
        var writer = new StudyReminderChoiceStore(folder.Root.FullName);
        Assert.IsNull(writer.Load());
        Assert.IsEmpty(folder.Root.GetFiles());
        writer.Save(Choices);

        var reader = new StudyReminderChoiceStore(folder.Root.FullName);
        var saved = reader.Load()!;
        Assert.AreEqual(Day, saved.Date);
        CollectionAssert.AreEqual(Choices.Dismissed, saved.Dismissed);
        Assert.AreEqual(Rest, saved.Snoozed);
        Assert.AreEqual(Choices.SnoozedUntil, saved.SnoozedUntil);

        reader.Save(new StudyReminderDecisions(Day.AddDays(1), [], null, null));
        var nextDay = writer.Load()!;
        Assert.AreEqual(Day.AddDays(1), nextDay.Date);
        Assert.IsEmpty(nextDay.Dismissed);
        Assert.IsNull(nextDay.Snoozed);
        Assert.HasCount(1, folder.Root.GetFiles());
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("{")]
    [DataRow("""{"Version":2,"Decisions":null}""")]
    [DataRow("""{"Version":1,"Decisions":{"Date":"2026-11-24","Dismissed":[null],"Snoozed":null,"SnoozedUntil":null}}""")]
    public void MalformedOrUnsupportedFile_IsPreservedEvenAfterMissingFileWasPreviouslyRead(string content)
    {
        using var folder = new ChoiceFolder();
        var store = new StudyReminderChoiceStore(folder.Root.FullName);
        Assert.IsNull(store.Load());
        string path = Path.Combine(folder.Root.FullName, "study-reminder-choices.json");
        File.WriteAllText(path, content);
        Assert.ThrowsExactly<InvalidDataException>(() => store.Load());
        Assert.ThrowsExactly<InvalidDataException>(() => store.Save(Choices));
        Assert.AreEqual(content, File.ReadAllText(path));
        Assert.HasCount(1, folder.Root.GetFiles());
    }

    [TestMethod]
    public void StaleWriter_LeavesTheNewChoiceIntact()
    {
        using var folder = new ChoiceFolder();
        var stale = new StudyReminderChoiceStore(folder.Root.FullName);
        Assert.IsNull(stale.Load());
        new StudyReminderChoiceStore(folder.Root.FullName).Save(Choices);
        Assert.ThrowsExactly<IOException>(() => stale.Save(Choices with { Dismissed = [] }));
        Assert.AreEqual(English, stale.Load()!.Dismissed.Single());
    }

    [TestMethod]
    public void OversizedFile_PreservesOriginalEvenWhenItsJsonIsValid()
    {
        using var folder = new ChoiceFolder();
        var store = new StudyReminderChoiceStore(folder.Root.FullName);
        store.Save(Choices);
        string path = folder.Root.GetFiles().Single().FullName;
        File.AppendAllText(path, new string(' ', StudyReminderChoiceStore.MaxFileBytes));
        var original = File.ReadAllBytes(path);
        Assert.ThrowsExactly<InvalidDataException>(() => store.Load());
        Assert.ThrowsExactly<InvalidDataException>(() => store.Save(Choices));
        CollectionAssert.AreEqual(original, File.ReadAllBytes(path));
    }

    [TestMethod]
    public void OversizedNewChoices_LeaveLastGoodSnapshotAvailableForNextDay()
    {
        using var folder = new ChoiceFolder();
        var store = new StudyReminderChoiceStore(folder.Root.FullName);
        store.Save(Choices);
        var oversized = Choices with { Dismissed = [English with { Title = new string('学', StudyReminderChoiceStore.MaxFileBytes / 4) }] };
        Assert.ThrowsExactly<InvalidDataException>(() => store.Save(oversized));
        Assert.AreEqual(English, store.Load()!.Dismissed.Single());
        store.Save(new StudyReminderDecisions(Day.AddDays(1), [], null, null));
        Assert.IsEmpty(store.Load()!.Dismissed);
    }

    private sealed class ChoiceFolder : IDisposable
    {
        public DirectoryInfo Root { get; } = Directory.CreateTempSubdirectory("DesktopOrganizer-ReminderChoices-");
        public void Dispose() => Root.Delete(true);
    }
}

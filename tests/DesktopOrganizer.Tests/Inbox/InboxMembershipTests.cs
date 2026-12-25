namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class InboxMembershipTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Batch_UsesCurrentSpellingAndRespectsExplicitAssignments(bool caseSensitive)
    {
        var comparer = caseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var inbox = new Dictionary<string, InboxItemInfo>(comparer);
        var current = new Dictionary<string, DesktopItemIdentityInfo>(comparer);
        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var manual = new GroupInfo { Id = "manual" };
        var automatic = new GroupInfo { Id = "auto", IsAutoCategory = true };
        var rule = new GroupInfo { Id = "rule", UserRuleId = "rule" };
        for (int i = 0; i < 200; i++)
        {
            string name = $"Note-{i:D3}.TXT";
            var identity = new DesktopItemIdentityInfo { FileId = name, LastKnownPath = name };
            current.Add(name, identity);
            inbox.Add(name.ToLowerInvariant(), new()
            {
                Identity = identity.Copy(), Reliability = ClassificationReliability.Reliable,
                SuggestedCategoryKey = "documents", SuggestedCategoryName = "文档"
            });
            if (i % 5 == 0) continue;
            candidates.Add(name);
            if (i % 5 == 4) continue;
            var owner = i % 5 == 1 ? manual : i % 5 == 2 ? automatic : rule;
            owner.ItemNames.Add(name);
            if (owner != manual) owner.ManuallyAssignedItemNames.Add(name.ToUpperInvariant());
        }
        var groups = new[] { manual, automatic, rule };
        var plans = InboxQueueManager.PlanAutomaticAcceptances(inbox, current, groups, false, candidates);
        Assert.HasCount(40, plans);
        Assert.AreEqual("Note-004.TXT", plans[0].DisplayName);
        Assert.AreEqual("Note-199.TXT", plans[^1].DisplayName);
        foreach (var plan in plans)
            Assert.IsTrue(InboxQueueManager.CompleteAcceptance(inbox, current, plan).Succeeded);
        Assert.HasCount(160, inbox);
        Assert.IsTrue(inbox.ContainsKey("note-000.txt"));
        Assert.HasCount(40, InboxQueueManager.PlanAutomaticAcceptances(inbox, current, groups, false));
    }
}

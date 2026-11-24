using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StudyAssistantSettingsTests
{
    [TestMethod]
    public void IsolatedSettings_OnlyKeepExplicitPreferencesAndCredentialsPerInstance()
    {
        var settings = new StudyAssistantSettings(null);
        Assert.AreEqual("deepseek-flash", settings.Model);
        Assert.IsFalse(settings.IsConfigured);
        Assert.ThrowsExactly<InvalidOperationException>(() => settings.GetApiKey());
        settings.SaveConnection("deepseek-flash", "sample-key");
        settings.AddPreference("  喜欢 45 分钟一轮。 ");
        settings.AddPreference("喜欢 45 分钟一轮。");
        var view = settings.Preferences;
        view[0] = "changed";
        CollectionAssert.AreEqual(new[] { "喜欢 45 分钟一轮。" }, settings.Preferences);
        settings.RemovePreference("喜欢 45 分钟一轮。");
        Assert.IsEmpty(settings.Preferences);
        Assert.IsFalse(new StudyAssistantSettings(null).IsConfigured);
        Assert.AreEqual("sample-key", settings.GetApiKey());
        settings.DeleteApiKey();
        Assert.IsFalse(settings.IsConfigured);
    }

    [TestMethod]
    public void FileSettings_RoundTripTheModelAndPreferencesWithoutPersistingTheKey()
    {
        using var folder = new SettingsFolder();
        var vault = new MemoryStudyAssistantCredential();
        var settings = new StudyAssistantSettings(folder.Path, vault);
        settings.SaveConnection("deepseek-v4-pro", "sample-original-token");
        settings.AddPreference("先做计算物理");
        var other = new StudyAssistantSettings(folder.Path, vault);
        Assert.AreEqual("deepseek-v4-pro", other.Model);
        CollectionAssert.AreEqual(new[] { "先做计算物理" }, other.Preferences);
        other.SaveConnection("deepseek-flash");
        Assert.AreEqual("sample-original-token", settings.GetApiKey());
        settings.SaveConnection("deepseek-flash", "sample-replacement-token");
        Assert.AreEqual("sample-replacement-token", other.GetApiKey());
        foreach (string file in Directory.GetFiles(folder.Path))
        {
            string content = File.ReadAllText(file);
            Assert.IsFalse(content.Contains("sample-original-token", StringComparison.Ordinal));
            Assert.IsFalse(content.Contains("sample-replacement-token", StringComparison.Ordinal));
        }
    }

    [TestMethod]
    public void CorruptOrMissingMainSettings_ProtectDataBeforeChangingCredentials()
    {
        using var folder = new SettingsFolder();
        var vault = new MemoryStudyAssistantCredential();
        var settings = new StudyAssistantSettings(folder.Path, vault);
        settings.SaveConnection("deepseek-v4-pro", "old-key");
        settings.AddPreference("先休息");
        string file = Path.Combine(folder.Path, "assistant-settings.json");
        File.WriteAllText(file, "{");
        Assert.IsNotNull(settings.Warning);
        Assert.ThrowsExactly<InvalidOperationException>(() => settings.SaveConnection("test-model", "new-key"));
        Assert.AreEqual("{", File.ReadAllText(file));
        Assert.AreEqual("old-key", vault.Read());
        File.Delete(file);
        Assert.ThrowsExactly<InvalidOperationException>(() => settings.AddPreference("下一条"));
        Assert.IsFalse(File.Exists(file));
        Assert.IsTrue(File.Exists(file + ".bak"));
    }

    [TestMethod]
    public void FileSaveFailure_RestoresOldCredentialAndModel()
    {
        using var folder = new SettingsFolder();
        var vault = new MemoryStudyAssistantCredential();
        var settings = new StudyAssistantSettings(folder.Path, vault);
        settings.SaveConnection("first-model", "old-key");
        string path = Path.Combine(folder.Path, "assistant-settings.json");
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.ThrowsExactly<IOException>(() => settings.SaveConnection("second-model", "new-key"));
        Assert.AreEqual("old-key", vault.Read());
        Assert.AreEqual("first-model", settings.Model);
    }

    [TestMethod]
    public void InvalidInput_LeavesTheExistingValuesIntact()
    {
        var settings = new StudyAssistantSettings(null);
        settings.SaveConnection("deepseek-flash", "keep-key");
        Assert.ThrowsExactly<ArgumentException>(() => settings.SaveConnection("../wrong", "never-written"));
        Assert.ThrowsExactly<ArgumentException>(() => settings.SaveConnection("valid-model", "invalid key"));
        Assert.ThrowsExactly<ArgumentException>(() => settings.AddPreference("one\ntwo"));
        for (int i = 0; i < StudyAssistantSettings.MaxPreferences; i++) settings.AddPreference($"偏好 {i}");
        Assert.ThrowsExactly<InvalidOperationException>(() => settings.AddPreference("多一条"));
        settings.AddPreference("偏好 1");
        Assert.AreEqual(StudyAssistantSettings.MaxPreferences, settings.Preferences.Length);
        Assert.AreEqual("keep-key", settings.GetApiKey());
        Assert.AreEqual("deepseek-flash", settings.Model);
    }

    private sealed class SettingsFolder : IDisposable
    {
        internal string Path { get; } = Directory.CreateTempSubdirectory("DesktopOrganizer-AssistantSettings-").FullName;
        public void Dispose()
        {
            File.Delete(System.IO.Path.Combine(Path, "assistant-settings.json"));
            File.Delete(System.IO.Path.Combine(Path, "assistant-settings.json.bak"));
            Directory.Delete(Path);
        }
    }
}

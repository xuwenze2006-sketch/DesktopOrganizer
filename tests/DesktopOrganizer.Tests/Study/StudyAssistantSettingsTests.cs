using System.IO;
using System.Windows;
using System.Windows.Controls;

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
    public void ReminderSwitch_UpgradesLegacySettingsAndPersistsIndependentlyOfCredentials()
    {
        using var folder = new SettingsFolder();
        string path = Path.Combine(folder.Path, "assistant-settings.json");
        const string legacy = """{"Version":1,"Model":"deepseek-v4-pro","Preferences":["先做计算物理"]}""";
        File.WriteAllText(path, legacy);
        var vault = new UnavailableCredential();
        var settings = new StudyAssistantSettings(folder.Path, vault);

        Assert.IsTrue(settings.RemindersEnabled);
        settings.SetRemindersEnabled(true);
        Assert.AreEqual(legacy, File.ReadAllText(path));
        Assert.IsFalse(File.Exists(path + ".bak"));

        settings.SetRemindersEnabled(false);
        var reloaded = new StudyAssistantSettings(folder.Path, vault);
        Assert.IsFalse(reloaded.RemindersEnabled);
        Assert.AreEqual("deepseek-v4-pro", reloaded.Model);
        CollectionAssert.AreEqual(new[] { "先做计算物理" }, reloaded.Preferences);
        reloaded.AddPreference("早点休息");
        Assert.IsFalse(settings.RemindersEnabled);
        reloaded.SetRemindersEnabled(true);
        Assert.IsTrue(settings.RemindersEnabled);
    }

    [TestMethod]
    public void Personality_UpgradesLegacySettingsAndKeepsOtherEditorsChanges()
    {
        using var folder = new SettingsFolder();
        string path = Path.Combine(folder.Path, "assistant-settings.json");
        const string legacy = """{"Version":1,"Model":"legacy-model","Preferences":["晚饭后学习"],"RemindersEnabled":false}""";
        File.WriteAllText(path, legacy);
        var editor = new StudyAssistantSettings(folder.Path, new UnavailableCredential());
        var other = new StudyAssistantSettings(folder.Path, new UnavailableCredential());

        Assert.AreEqual(PetPersonality.Default, editor.Personality);
        editor.SavePersonality(PetPersonality.Default);
        Assert.AreEqual(legacy, File.ReadAllText(path));
        other.AddPreference("先读一页");
        editor.SavePersonality(new(PetTemperament.Playful, "  喜欢押韵\n偶尔猜谜  "));
        other.SaveConnection("another-model");
        var reloaded = new StudyAssistantSettings(folder.Path, new UnavailableCredential());
        Assert.AreEqual(new PetPersonality(PetTemperament.Playful, "喜欢押韵\n偶尔猜谜"), reloaded.Personality);
        Assert.AreEqual("another-model", reloaded.Model);
        CollectionAssert.AreEqual(new[] { "晚饭后学习", "先读一页" }, reloaded.Preferences);
        Assert.IsFalse(reloaded.RemindersEnabled);
        editor.SavePersonality(PetPersonality.Default);
        Assert.AreEqual(PetPersonality.Default, reloaded.Personality);
    }

    [TestMethod]
    public void Personality_RejectsInvalidDescriptionsAndTemperamentsBeforeWriting()
    {
        var settings = new StudyAssistantSettings(null, new UnavailableCredential());
        var longest = new PetPersonality(PetTemperament.Focused, new string('学', StudyAssistantSettings.MaxPersonalityDescriptionLength));
        settings.SavePersonality(longest);
        Assert.ThrowsExactly<ArgumentException>(() => settings.SavePersonality(longest with { Description = longest.Description + "习" }));
        Assert.ThrowsExactly<ArgumentException>(() => settings.SavePersonality(longest with { Temperament = (PetTemperament)99 }));
        Assert.ThrowsExactly<ArgumentException>(() => settings.SavePersonality(longest with { Description = "眼前\0一步" }));
        Assert.AreEqual(longest, settings.Personality);
    }

    [STATestMethod]
    public void PersonalityEditor_PreviewsAndSavesIndependentlyOfConnectionFields()
    {
        var settings = new StudyAssistantSettings(null);
        var window = new StudyAssistantSettingsWindow(settings, new StudyAssistantClient(settings));
        try
        {
            Assert.AreEqual(PetTemperament.Gentle, window.PersonalityBox.SelectedValue);
            Assert.AreEqual(3, window.PersonalityBox.Items.Count);
            Assert.AreEqual(StudyAssistantSettings.MaxPersonalityDescriptionLength, window.CharacterDescription.MaxLength);
            window.ModelBox.Text = "尚未保存的模型";
            window.KeyBox.Password = "pending-key";
            window.PersonalityBox.SelectedValue = PetTemperament.Playful;
            StringAssert.Contains(window.PersonalityPreview.Text, new PetPersonality(PetTemperament.Playful, "").Greeting());
            window.CharacterDescription.Text = "帮我想小谜语";
            Assert.AreEqual(PetPersonality.Default, settings.Personality);
            window.SavePersonalityButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual(new PetPersonality(PetTemperament.Playful, "帮我想小谜语"), settings.Personality);
            Assert.AreEqual(StudyAssistantSettings.DefaultModel, settings.Model);
            Assert.IsFalse(settings.IsConfigured);
            Assert.AreEqual("pending-key", window.KeyBox.Password);

            window.PersonalityBox.SelectedValue = PetTemperament.Focused;
            window.CharacterDescription.Clear();
            window.ModelBox.Text = "test-model";
            window.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual("test-model", settings.Model);
            Assert.AreEqual(PetTemperament.Playful, settings.Personality.Temperament);
            Assert.AreEqual(PetTemperament.Focused, window.PersonalityBox.SelectedValue);
            window.SavePersonalityButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual(new PetPersonality(PetTemperament.Focused, ""), settings.Personality);
        }
        finally { window.Close(); }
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
        Assert.IsFalse(settings.RemindersEnabled);
        Assert.ThrowsExactly<InvalidOperationException>(() => settings.SetRemindersEnabled(true));
        Assert.ThrowsExactly<InvalidOperationException>(() => settings.SavePersonality(PetPersonality.Default));
        Assert.ThrowsExactly<InvalidOperationException>(() => settings.SaveConnection("test-model", "new-key"));
        Assert.AreEqual("{", File.ReadAllText(file));
        Assert.AreEqual("old-key", vault.Read());
        File.Delete(file);
        Assert.ThrowsExactly<InvalidOperationException>(() => settings.AddPreference("下一条"));
        Assert.ThrowsExactly<InvalidOperationException>(() => settings.SavePersonality(new(PetTemperament.Playful, "")));
        Assert.IsFalse(File.Exists(file));
        Assert.IsTrue(File.Exists(file + ".bak"));
    }

    [TestMethod]
    public void MalformedPersonality_ProtectsExistingSettings()
    {
        using var folder = new SettingsFolder();
        string path = Path.Combine(folder.Path, "assistant-settings.json");
        const string invalid = """{"Version":1,"Model":"test-model","Preferences":[],"Personality":{"Temperament":99,"Description":""}}""";
        File.WriteAllText(path, invalid);
        var settings = new StudyAssistantSettings(folder.Path, new UnavailableCredential());
        Assert.IsNotNull(settings.Warning);
        Assert.AreEqual(PetPersonality.Default, settings.Personality);
        Assert.ThrowsExactly<InvalidOperationException>(() => settings.SavePersonality(PetPersonality.Default));
        Assert.AreEqual(invalid, File.ReadAllText(path));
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

    private sealed class UnavailableCredential : IStudyAssistantCredential
    {
        public string? Read() => throw new AssertFailedException("本地设置不应访问密钥。");
        public void Write(string key) => throw new AssertFailedException("本地设置不应更改密钥。");
        public void Delete() => throw new AssertFailedException("本地设置不应删除密钥。");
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

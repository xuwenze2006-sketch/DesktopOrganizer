namespace DesktopOrganizer;

public partial class StudyAssistantSettingsWindow : Window
{
    private readonly StudyAssistantSettings _settings;
    private readonly StudyAssistantClient _client;
    private CancellationTokenSource? _testing;
    private bool _closed;

    internal StudyAssistantSettingsWindow(StudyAssistantSettings settings, StudyAssistantClient client)
    {
        _settings = settings;
        _client = client;
        InitializeComponent();
        ModelBox.Text = settings.Model;
        foreach (var temperament in Enum.GetValues<PetTemperament>())
        {
            var personality = new PetPersonality(temperament, "");
            PersonalityBox.Items.Add(new ComboBoxItem { Content = personality.Name, Tag = temperament });
        }
        var current = settings.Personality;
        PersonalityBox.SelectedValue = current.Temperament;
        CharacterDescription.MaxLength = StudyAssistantSettings.MaxPersonalityDescriptionLength;
        CharacterDescription.Text = current.Description;
        Refresh();
        Status.Text = settings.Warning ?? "";
        Closed += (_, _) => { _closed = true; _testing?.Cancel(); KeyBox.Clear(); };
    }

    internal void FocusPersonality()
    {
        if (IsLoaded)
        {
            PersonalityBox.Focus();
            PersonalitySection.BringIntoView();
        }
        else Loaded += FocusPersonalityOnLoad;
    }

    private void FocusPersonalityOnLoad(object sender, RoutedEventArgs e)
    {
        Loaded -= FocusPersonalityOnLoad;
        FocusPersonality();
    }

    private void Personality_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (PersonalityBox.SelectedValue is PetTemperament temperament)
            PersonalityPreview.Text = "“" + new PetPersonality(temperament, "").Greeting() + "”";
    }

    private void SavePersonality_Click(object sender, RoutedEventArgs e)
    {
        if (PersonalityBox.SelectedValue is not PetTemperament temperament) return;
        try
        {
            _settings.SavePersonality(new(temperament, CharacterDescription.Text));
            CharacterDescription.Text = _settings.Personality.Description;
            Status.Text = "桌宠人格已保存。";
        }
        catch (Exception error) { ShowError(error); }
    }

    private void Refresh()
    {
        bool configured = _settings.IsConfigured;
        bool writable = _settings.Warning is null;
        bool editing = _testing is null;
        KeyHint.Text = configured ? "已保存密钥。留空沿用，输入新密钥可替换。" : "密钥保存在此 Windows 用户的凭据管理器中。";
        ForgetButton.IsEnabled = configured && editing;
        SaveButton.IsEnabled = writable && editing;
        SavePersonalityButton.IsEnabled = writable;
        KeyBox.IsEnabled = ModelBox.IsEnabled = editing;
        TestButton.Content = editing ? "测试连接" : "取消测试";
        var preferences = _settings.Preferences;
        PreferenceList.ItemsSource = preferences;
        PreferenceList.Visibility = RemovePreferenceButton.Visibility = preferences.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        EmptyPreferences.Visibility = preferences.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        RemovePreferenceButton.IsEnabled = writable && PreferenceList.SelectedItem is string;
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (_testing is not null) { _testing.Cancel(); return; }
        using var cancellation = new CancellationTokenSource();
        _testing = cancellation;
        try
        {
            string key = KeyBox.Password.Length == 0 ? _settings.GetApiKey() : StudyAssistantSettings.ValidateKey(KeyBox.Password);
            string model = StudyAssistantSettings.ValidateModel(ModelBox.Text);
            Refresh();
            Status.Text = "正在测试 DeepSeek 连接…";
            await _client.TestConnectionAsync(model, key, cancellation.Token);
            if (!_closed) Status.Text = "连接成功。";
        }
        catch (OperationCanceledException) { if (!_closed) Status.Text = "连接测试已取消。"; }
        catch (Exception error) { if (!_closed) ShowError(error); }
        finally { _testing = null; if (!_closed) Refresh(); }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _settings.SaveConnection(ModelBox.Text, KeyBox.Password.Length == 0 ? null : KeyBox.Password);
            KeyBox.Clear();
            ModelBox.Text = _settings.Model;
            Refresh();
            Status.Text = "连接设置已保存。";
        }
        catch (Exception error) { ShowError(error); }
    }

    private void Forget_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "从 Windows 凭据管理器移除 DeepSeek 密钥？", "移除密钥",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try { _settings.DeleteApiKey(); KeyBox.Clear(); Refresh(); Status.Text = "已移除密钥。"; }
        catch (Exception error) { ShowError(error); }
    }

    private void PreferenceSelection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (RemovePreferenceButton is not null)
            RemovePreferenceButton.IsEnabled = PreferenceList.SelectedItem is string && _settings.Warning is null;
    }

    private void RemovePreference_Click(object sender, RoutedEventArgs e)
    {
        if (PreferenceList.SelectedItem is not string value) return;
        try { _settings.RemovePreference(value); Refresh(); Status.Text = "已删除偏好。"; }
        catch (Exception error) { ShowError(error); }
    }

    private void ShowError(Exception error) => Status.Text = error is InvalidOperationException or ArgumentException
        ? error.Message : "操作未完成，请检查网络连接及本地设置的访问权限。";

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}

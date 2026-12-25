namespace DesktopOrganizer;

internal sealed class StudyAssistantSettings
{
    internal const string DefaultModel = "deepseek-flash";
    internal const int MaxPreferences = 24;
    internal const int MaxPreferenceLength = 200;
    internal const int MaxPersonalityDescriptionLength = 300;

    private sealed record Document(int Version, string Model, string[] Preferences)
    {
        public bool RemindersEnabled { get; init; } = true;
        public PetPersonality Personality { get; init; } = PetPersonality.Default;
    }
    private static readonly Document Defaults = new(1, DefaultModel, []);
    private static readonly object Gate = new();
    private readonly string? _path;
    private readonly IStudyAssistantCredential _credential;
    private Document _memory = Defaults;

    internal StudyAssistantSettings(string? root)
        : this(root, root is null ? new MemoryStudyAssistantCredential() : new WindowsStudyAssistantCredential()) { }

    internal StudyAssistantSettings(string? root, IStudyAssistantCredential credential)
    {
        _path = root is null ? null : Path.Combine(Path.GetFullPath(root), "assistant-settings.json");
        _credential = credential;
    }

    internal string Model => ReadForDisplay(out _).Model;
    internal string[] Preferences => [.. ReadForDisplay(out _).Preferences];
    internal string? Warning { get { ReadForDisplay(out string? warning); return warning; } }
    internal bool RemindersEnabled => ReadForDisplay(out var warning).RemindersEnabled && warning is null;
    internal PetPersonality Personality => ReadForDisplay(out _).Personality;

    internal bool IsConfigured
    {
        get
        {
            try { return _credential.Read() is { Length: > 0 }; }
            catch (InvalidOperationException) { return false; }
        }
    }

    internal string GetApiKey() => _credential.Read() is { Length: > 0 } key
        ? key : throw new InvalidOperationException("请先在学习助手设置中填写 DeepSeek API 密钥。");

    internal static string ValidateModel(string model)
    {
        string value = model.Trim();
        if (value.Length is 0 or > 100 || !value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
            throw new ArgumentException("模型名称应为 1 到 100 个英文字母、数字、短横线、下划线或点。");
        return value;
    }

    internal static string ValidateKey(string key)
    {
        string value = key.Trim();
        if (value.Length is 0 or > 512 || value.Any(c => c is < '!' or > '~'))
            throw new ArgumentException("请填写有效的 DeepSeek API 密钥。");
        return value;
    }

    internal void SaveConnection(string model, string? replacementKey = null)
    {
        model = ValidateModel(model);
        if (replacementKey != null) replacementKey = ValidateKey(replacementKey);
        lock (Gate)
        {
            Document current = Read();
            string? oldKey = replacementKey is null ? null : _credential.Read();
            bool changedKey = replacementKey is not null && oldKey != replacementKey;
            if (changedKey) _credential.Write(replacementKey!);
            try
            {
                if (current.Model != model) Write(current with { Model = model });
            }
            catch
            {
                if (changedKey)
                {
                    if (oldKey is null) _credential.Delete();
                    else _credential.Write(oldKey);
                }
                throw;
            }
        }
    }

    internal void DeleteApiKey() { lock (Gate) _credential.Delete(); }

    internal void SavePersonality(PetPersonality value)
    {
        var normalized = value with { Description = value.Description.Trim() };
        if (!ValidPersonality(normalized))
            throw new ArgumentException($"请选择有效的性格，并将角色设定控制在 {MaxPersonalityDescriptionLength} 字以内。");
        lock (Gate)
        {
            Document current = Read();
            if (current.Personality != normalized) Write(current with { Personality = normalized });
        }
    }

    // 作坊只负责语气。保留在另一处更新的角色背景，避免用旧试选覆盖新性格。
    internal void SetTemperament(PetTemperament original, PetTemperament next)
    {
        if (!Enum.IsDefined(next)) throw new ArgumentOutOfRangeException(nameof(next));
        lock (Gate)
        {
            var current = Read();
            if (current.Personality.Temperament == next) return;
            if (current.Personality.Temperament != original)
                throw new InvalidOperationException("性格已在别处更改，请重新打开作坊。");
            Write(current with { Personality = current.Personality with { Temperament = next } });
        }
    }

    internal void SetRemindersEnabled(bool enabled)
    {
        lock (Gate)
        {
            Document current = Read();
            if (current.RemindersEnabled != enabled) Write(current with { RemindersEnabled = enabled });
        }
    }

    internal void AddPreference(string preference)
    {
        string value = preference.Trim();
        if (!ValidPreference(value))
            throw new ArgumentException($"偏好必须是 1 到 {MaxPreferenceLength} 字的单行文字。");
        lock (Gate)
        {
            Document current = Read();
            if (current.Preferences.Contains(value, StringComparer.Ordinal)) return;
            if (current.Preferences.Length >= MaxPreferences)
                throw new InvalidOperationException($"最多保留 {MaxPreferences} 条偏好，请在设置中删除一些旧偏好。");
            Write(current with { Preferences = [.. current.Preferences, value] });
        }
    }

    internal void RemovePreference(string value)
    {
        lock (Gate)
        {
            Document current = Read();
            string[] remaining = current.Preferences.Where(p => p != value).ToArray();
            if (remaining.Length != current.Preferences.Length) Write(current with { Preferences = remaining });
        }
    }

    private Document ReadForDisplay(out string? warning)
    {
        lock (Gate)
        {
            try { var value = Read(); warning = null; return value; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                warning = "学习助手设置无法读取。请检查设置文件或备份，原文件已保留。";
                return Defaults;
            }
        }
    }

    private Document Read()
    {
        if (_path is null) return _memory;
        try
        {
            using var input = File.OpenRead(_path);
            if (input.Length > 64 * 1024) throw new JsonException();
            Document? value = JsonSerializer.Deserialize<Document>(input);
            if (value is null || value.Version != 1 || value.Model is null || value.Model != ValidateModel(value.Model)
                || !ValidPersonality(value.Personality)
                || value.Preferences is null || value.Preferences.Length > MaxPreferences
                || !value.Preferences.All(ValidPreference)
                || value.Preferences.Distinct(StringComparer.Ordinal).Count() != value.Preferences.Length)
                throw new JsonException();
            return value;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            if (File.Exists(_path + ".bak")) throw new InvalidOperationException("学习助手设置主文件缺失，已保留备份。");
            return Defaults;
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            throw new InvalidOperationException("学习助手设置无法识别，已保留原文件。");
        }
    }

    private static bool ValidPreference(string? value) =>
        value is { Length: > 0 and <= MaxPreferenceLength } && value == value.Trim() && !value.Any(char.IsControl);

    private static bool ValidPersonality(PetPersonality? value) => value is not null
        && Enum.IsDefined(value.Temperament) && value.Description is { Length: <= MaxPersonalityDescriptionLength } description
        && description == description.Trim() && !description.Any(c => char.IsControl(c) && c is not ('\r' or '\n'));

    private void Write(Document value)
    {
        if (_path is null) { _memory = value; return; }
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        string temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(output, value);
                output.Flush(flushToDisk: true);
            }
            if (File.Exists(_path)) File.Replace(temporary, _path, _path + ".bak");
            else File.Move(temporary, _path);
        }
        finally { File.Delete(temporary); }
    }
}

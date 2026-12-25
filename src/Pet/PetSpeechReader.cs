using System.Globalization;

namespace DesktopOrganizer;

internal interface IPetSpeechReader : IDisposable
{
    void Speak(string text, Action<string?>? completed = null, Action? started = null);
    void Stop();
}

/// <summary>
/// UI 线程只提交最新一句。语音选择、播放、中断和 COM 释放都在同一后台 STA 完成。
/// 没有待播内容时退出工作线程，停止或替换后丢弃尚未送达的回调。
/// </summary>
internal sealed class PetSpeechReader : IPetSpeechReader
{
    internal interface IVoice : IDisposable
    {
        void Speak(string text, int flags);
        bool WaitUntilDone(int milliseconds);
    }

    private sealed record Request(long Version, string Text, Action<string?>? Completed, Action? Started);
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Func<IVoice?> _open;
    private readonly object _gate = new();
    private Request? _pending;
    private long _version;
    private bool _running;
    private bool _disposed;

    internal PetSpeechReader() : this(SapiVoice.Open) { }
    internal PetSpeechReader(Func<IVoice?> open) => _open = open;

    public void Speak(string text, Action<string?>? completed = null, Action? started = null)
    {
        string excerpt = Excerpt(text);
        lock (_gate)
        {
            if (_disposed) return;
            _pending = new Request(++_version, excerpt, completed, started);
            if (_running) return;
            var worker = new Thread(Run) { Name = "DesktopOrganizer.PetSpeech", IsBackground = true };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            _running = true;
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _pending = null;
            ++_version;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Stop();
        }
    }

    private bool Current(Request request)
    {
        lock (_gate) return request.Version == _version;
    }

    private void Run()
    {
        while (true)
        {
            Request request;
            lock (_gate)
            {
                if (_pending is null) { _running = false; return; }
                request = _pending;
                _pending = null;
            }

            string? error;
            try { error = Play(request); }
            catch (Exception)
            {
                // 语音组件的异常可能含有对话原文，不写入日志或回显。
                error = "暂时无法朗读，请检查 Windows 语音和声音输出。";
            }
            if (request.Completed is { } done && Current(request) && !_dispatcher.HasShutdownStarted)
                _ = _dispatcher.InvokeAsync(() => { if (Current(request)) done(error); });
        }
    }

    private string? Play(Request request)
    {
        if (request.Text.Length == 0 || !Current(request)) return null;
        using var voice = _open();
        if (voice is null) return "找不到本地中文语音，请先安装 Windows 中文语音包。";
        if (!Current(request)) return null;

        // SVSFlagsAsync | SVSFPurgeBeforeSpeak | SVSFIsNotXML，回复只作为普通文本。
        const int flags = 1 | 2 | 16;
        var elapsed = Stopwatch.StartNew();
        voice.Speak(request.Text, flags);
        if (request.Started is { } started && !_dispatcher.HasShutdownStarted)
            _ = _dispatcher.InvokeAsync(() => { if (Current(request)) started(); });
        while (Current(request) && elapsed.Elapsed < TimeSpan.FromMinutes(2))
            if (voice.WaitUntilDone(40)) return null;
        voice.Speak("", flags);
        return "朗读已超时，请检查 Windows 语音设置。";
    }

    internal static string Excerpt(string text)
    {
        const int limit = 160;
        text = text.Trim();
        if (text.Length <= limit) return text;
        int boundary = text.AsSpan(0, limit).LastIndexOfAny("。！？!?\n");
        int end = boundary >= 0 ? boundary + 1 : char.IsHighSurrogate(text[limit - 1]) ? limit - 1 : limit;
        return text[..end].TrimEnd();
    }

    internal static bool IsChineseVoice(string token, string language)
    {
        const string prefix = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech\Voices\Tokens\TTS_MS_ZH-";
        if (!token.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        return int.TryParse(language.Split(';')[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int lcid)
            && lcid is 0x804 or 0x404 or 0xc04 or 0x1004 or 0x1404;
    }

    private sealed class SapiVoice(object speaker) : IVoice
    {
        public static IVoice? Open()
        {
            var type = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (type is null) return null;
            object? voice = Activator.CreateInstance(type);
            if (voice is null) return null;
            object? voices = null;
            try
            {
                voices = ((dynamic)voice).GetVoices("Vendor=Microsoft", "Language=804");
                int count = ((dynamic)voices).Count;
                for (int index = 0; index < count; index++)
                {
                    object token = ((dynamic)voices).Item(index);
                    try
                    {
                        string id = ((dynamic)token).Id;
                        string language = ((dynamic)token).GetAttribute("Language");
                        if (!IsChineseVoice(id, language)) continue;
                        ((dynamic)voice).Voice = token;
                        var selected = new SapiVoice(voice);
                        voice = null;
                        return selected;
                    }
                    finally { Release(token); }
                }
                return null;
            }
            finally
            {
                Release(voices);
                Release(voice);
            }
        }

        private static void Release(object? value)
        {
            if (value is not null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
        }

        public void Speak(string text, int flags) => ((dynamic)speaker).Speak(text, flags);
        public bool WaitUntilDone(int milliseconds) => ((dynamic)speaker).WaitUntilDone(milliseconds);
        public void Dispose() => Release(speaker);
    }
}

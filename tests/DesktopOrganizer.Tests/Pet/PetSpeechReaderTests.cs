using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PetSpeechReaderTests
{
    [TestMethod]
    public void ShortReplyPrefersASentenceBoundaryAndDoesNotSplitSurrogates()
    {
        Assert.AreEqual("好呀！", PetSpeechReader.Excerpt("  好呀！  "));
        Assert.AreEqual("我听见了。我们先读这一句！",
            PetSpeechReader.Excerpt("我听见了。我们先读这一句！" + new string('学', 161)));
        var prefix = new string('你', 159);
        Assert.AreEqual(prefix, PetSpeechReader.Excerpt(prefix + "🌟好"));
        Assert.AreEqual(prefix + "！", PetSpeechReader.Excerpt(prefix + "！好"));
    }

    [TestMethod]
    [DataRow("TTS_MS_ZH-CN_HUIHUI_11.0", "804", true)]
    [DataRow("TTS_MS_ZH-TW_HANHAN_11.0", "0404;409", true)]
    [DataRow("TTS_MS_EN-US_ZIRA_11.0", "409;804", false)]
    [DataRow("TTS_MS_ZH-CN_HUIHUI_11.0", "409", false)]
    [DataRow("WebVoice", "804", false)]
    [DataRow("TTS_MS_ZH-CN_HUIHUI_11.0", "", false)]
    public void OnlyChineseDesktopVoicesAreEligible(string token, string language, bool expected)
    {
        const string root = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Speech\Voices\Tokens\";
        Assert.AreEqual(expected, PetSpeechReader.IsChineseVoice(root + token, language));
        Assert.IsFalse(PetSpeechReader.IsChineseVoice(@"HKEY_CURRENT_USER\" + token, language));
    }

    [STATestMethod]
    public void SpeaksOnlyOnDemandOnOneBackgroundApartmentAndRepliesOnDispatcher()
    {
        var voice = new FakeVoice();
        int created = 0;
        int caller = Environment.CurrentManagedThreadId;
        using var reader = new PetSpeechReader(() =>
        {
            created++;
            voice.RecordThread();
            return voice;
        });
        reader.Stop();
        Assert.AreEqual(0, created);
        const string content = "<audio src='https://example.invalid/file'>文本</audio>";
        var finished = new TaskCompletionSource<string?>();
        int completedOn = 0;
        int startedOn = 0;
        reader.Speak(content, message =>
        {
            completedOn = Environment.CurrentManagedThreadId;
            finished.SetResult(message);
        }, () => startedOn = Environment.CurrentManagedThreadId);
        StudyPetChatTests.ChatFixture.Wait(finished.Task);
        Assert.IsNull(finished.Task.GetAwaiter().GetResult());
        Assert.AreEqual(caller, startedOn);
        Assert.AreEqual(caller, completedOn);
        Assert.AreEqual(1, created);
        Assert.AreEqual((content, 19), voice.Spoken.Single(), "异步、清空旧语音、禁止 XML。");
        Assert.IsTrue(voice.Disposed);
        Assert.AreEqual(1, voice.Threads.Distinct().Count());
        Assert.AreNotEqual(caller, voice.Threads.First());
        Assert.AreEqual(ApartmentState.STA, voice.Apartment);
    }

    [STATestMethod]
    public void OnlyLatestRequestSurvivesInterruptionsAndSlowVoiceStartup()
    {
        var stale = new FakeVoice();
        var current = new FakeVoice();
        using var starting = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        int calls = 0;
        using var reader = new PetSpeechReader(() =>
        {
            if (++calls > 1) return current;
            starting.Set();
            release.Wait(TimeSpan.FromSeconds(5));
            return stale;
        });
        var messages = new List<string?>();
        var finished = new TaskCompletionSource<string?>();
        reader.Speak("第一句", messages.Add, () => messages.Add("已被替换，不能启动口型"));
        try
        {
            Assert.IsTrue(starting.Wait(TimeSpan.FromSeconds(5)));
            reader.Speak("第二句", messages.Add);
            reader.Speak("第三句", finished.SetResult);
        }
        finally { release.Set(); }
        StudyPetChatTests.ChatFixture.Wait(finished.Task);
        Assert.IsTrue(stale.Disposed);
        Assert.IsEmpty(stale.Spoken);
        Assert.IsEmpty(messages);
        Assert.AreEqual("第三句", current.Spoken.Single().Text);
    }

    [STATestMethod]
    [DataRow("stop")]
    [DataRow("replace")]
    [DataRow("dispose")]
    public void ActiveSpeechCanBeInterruptedAndStaleCallbacksAreDropped(string operation)
    {
        var active = new FakeVoice { Hold = true };
        var next = new FakeVoice();
        int calls = 0;
        using var reader = new PetSpeechReader(() => ++calls == 1 ? active : next);
        var messages = new List<string?>();
        reader.Speak("正在读", messages.Add);
        StudyPetChatTests.ChatFixture.Wait(active.Started.Task);
        var finished = new TaskCompletionSource<string?>();
        if (operation == "replace") reader.Speak("新回复", finished.SetResult);
        else if (operation == "stop") reader.Stop();
        else { reader.Dispose(); reader.Speak("已关闭", messages.Add); }
        StudyPetChatTests.ChatFixture.Wait(active.Released.Task);
        if (operation == "replace")
        {
            StudyPetChatTests.ChatFixture.Wait(finished.Task);
            Assert.AreEqual("新回复", next.Spoken.Single().Text);
        }
        else Assert.IsEmpty(next.Spoken);
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        Assert.IsEmpty(messages);
        Assert.AreEqual(("", 19), active.Spoken.Last());
    }

    [STATestMethod]
    public void StopAlsoSuppressesCompletionAlreadyPostedToTheWindow()
    {
        using var posted = new ManualResetEventSlim();
        var dispatcher = Dispatcher.CurrentDispatcher;
        using var reader = new PetSpeechReader(() => new FakeVoice());
        bool invoked = false;
        void MarkPosted(object? sender, DispatcherHookEventArgs args)
        {
            if (args.Operation.Priority == DispatcherPriority.Normal) posted.Set();
        }
        dispatcher.Hooks.OperationPosted += MarkPosted;
        try
        {
            reader.Speak("已经读完", _ => invoked = true);
            Assert.IsTrue(posted.Wait(TimeSpan.FromSeconds(5)));
            reader.Stop();
        }
        finally { dispatcher.Hooks.OperationPosted -= MarkPosted; }
        dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        Assert.IsFalse(invoked);
    }

    [STATestMethod]
    public void MissingVoiceAndDeviceFailuresAreRecoverableAndDoNotLeakInput()
    {
        int calls = 0;
        var broken = new FakeVoice { Fails = true };
        using var reader = new PetSpeechReader(() => (++calls) switch { 1 => null, 2 => broken, _ => new FakeVoice() });
        string? Speak()
        {
            var result = new TaskCompletionSource<string?>();
            reader.Speak("不记录这段话", result.SetResult);
            StudyPetChatTests.ChatFixture.Wait(result.Task);
            return result.Task.GetAwaiter().GetResult();
        }
        StringAssert.Contains(Speak()!, "中文");
        var message = Speak();
        Assert.IsFalse(string.IsNullOrEmpty(message));
        Assert.IsFalse(message!.Contains("不记录这段话", StringComparison.Ordinal));
        Assert.IsTrue(broken.Disposed);
        Assert.IsNull(Speak());
    }

    private sealed class FakeVoice : PetSpeechReader.IVoice
    {
        internal bool Hold, Fails, Disposed;
        internal ApartmentState Apartment;
        internal readonly ConcurrentQueue<int> Threads = new();
        internal readonly ConcurrentQueue<(string Text, int Flags)> Spoken = new();
        internal readonly TaskCompletionSource Started = new(), Released = new();

        internal void RecordThread()
        {
            Threads.Enqueue(Environment.CurrentManagedThreadId);
            Apartment = Thread.CurrentThread.GetApartmentState();
        }

        public void Speak(string text, int flags)
        {
            RecordThread();
            Spoken.Enqueue((text, flags));
            if (Fails) throw new COMException(text);
            Started.TrySetResult();
        }

        public bool WaitUntilDone(int milliseconds)
        {
            RecordThread();
            if (Hold) Thread.Sleep(milliseconds);
            return !Hold;
        }

        public void Dispose()
        {
            RecordThread();
            Disposed = true;
            Released.TrySetResult();
        }
    }
}

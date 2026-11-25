using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ChatFixture = DesktopOrganizer.Tests.StudyPetChatTests.ChatFixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PetBubbleChatTests
{
    [STATestMethod]
    public void HiddenNativeEditorCanActivateAndRemovesItsBubbleRegionWhenExpanded()
    {
        using var fixture = new ChatFixture();
        var chat = fixture.Window;
        chat.SetBubbleMode(true);
        var handle = new WindowInteropHelper(chat).EnsureHandle();
        Assert.AreNotEqual(IntPtr.Zero, handle);
        Assert.AreEqual(0, GetWindowLong(handle, -20) & 0x08000000, "气泡输入窗必须允许键盘激活。");
        Assert.IsTrue(GetWindowRgnBox(handle, out _) > 1, "紧凑窗口应有可见的气泡区域。");
        chat.SetBubbleMode(false);
        Assert.AreEqual(0, GetWindowRgnBox(handle, out _), "展开后系统窗口不能仍被裁成气泡形状。");
        Assert.IsFalse(chat.IsVisible);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern int GetWindowRgnBox(IntPtr hwnd, out NativeBounds bounds);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBounds { public int Left, Top, Right, Bottom; }

    [STATestMethod]
    public void ReplyAndExpandUseTheSameConversationAndKeepTheUnsentDraft()
    {
        using var fixture = new ChatFixture();
        var chat = fixture.Window;
        const string greeting = "今天想从哪里开始？";
        chat.SetBubbleMode(true, greeting);
        Assert.IsTrue(chat.IsBubbleMode);
        Assert.AreEqual(greeting, chat.CompactReply.Text);
        Assert.AreEqual(WindowStyle.None, chat.WindowStyle);
        Assert.IsFalse(chat.ShowInTaskbar);
        Assert.IsTrue(chat.ShowActivated);

        chat.MessageBoxInput.Text = "鼓励我";
        chat.SendButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(fixture.LastBubble, chat.CompactReply.Text);
        Assert.AreEqual(PetPersonality.Default.Encourage(), chat.CompactReply.Text);
        Assert.IsEmpty(fixture.Handler.Requests);

        const string unsent = "那我先读哪一段？";
        chat.MessageBoxInput.Text = unsent;
        int entries = chat.Conversation.Children.Count;
        chat.ExpandRequested += () => chat.SetBubbleMode(false);
        chat.ExpandChatButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.IsFalse(chat.IsBubbleMode);
        Assert.AreEqual(unsent, chat.MessageBoxInput.Text);
        Assert.AreEqual(entries, chat.Conversation.Children.Count);
        chat.SetBubbleMode(true);
        Assert.AreEqual(unsent, chat.MessageBoxInput.Text);
        Assert.AreEqual(fixture.LastBubble, chat.CompactReply.Text);
        CheckLayout(chat, "pet-bubble-chat.png");
    }

    [STATestMethod]
    public void ReplyUsesThePetMessageThatWasClickedEvenWhenReturningToAnExistingBubble()
    {
        using var fixture = new ChatFixture();
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        fixture.Window.SetBubbleMode(true, "今天要读英语。");
        fixture.Send("从哪里开始？");
        const string reminder = "轮到听力练习了。";
        fixture.Window.SetBubbleMode(true, reminder);
        fixture.Window.SetBubbleMode(true, reminder);
        Assert.AreEqual(reminder, fixture.LastBubble);
        fixture.Send("这项要怎么做？");
        string request = fixture.Handler.Requests.Last();
        StringAssert.Contains(request, reminder);
        Assert.AreEqual(request.IndexOf(reminder, StringComparison.Ordinal), request.LastIndexOf(reminder, StringComparison.Ordinal));
    }

    [STATestMethod]
    public void BubbleFitsAShortReplyAndGrowsForLongTextWithoutLosingTheComposer()
    {
        using var fixture = new ChatFixture();
        var chat = fixture.Window;
        chat.Width = 480;
        chat.Height = 525;
        const string greeting = "嗯？靠一会儿也好。";
        chat.SetBubbleMode(true, greeting);
        var shortHeight = CheckLayout(chat, "pet-bubble-short.png");
        Assert.IsLessThan(150d, shortHeight, "一句回复应比旧版 172 DIP 的气泡明显更紧凑。");
        Assert.AreEqual(0d, chat.CompactScroll.ScrollableHeight, .01);
        Assert.IsFalse(chat.SendButton.IsEnabled);
        Assert.AreEqual(Visibility.Visible, chat.CompactPlaceholder.Visibility);

        const string longReply = "先挑一句你最想弄懂的话，我们一起读。\n\n" +
            "第一遍只听节奏，留意说话的人在哪儿停顿。第二遍试着跟读，把卡住的那个词圈出来。\n\n" +
            "遇到生词时，可以看看前后两句，先猜猜作者想说什么，再回头对照词义。\n\n" +
            "最后合上笔记，用自己的话讲给我听。一句话就好，我会接着问你最有意思的地方。";
        chat.SetBubbleMode(true, longReply);
        var longHeight = CheckLayout(chat, "pet-bubble-long.png");
        Assert.IsGreaterThan(shortHeight + 15, longHeight);
        Assert.IsLessThanOrEqualTo(235d, longHeight);
        Assert.IsGreaterThan(0d, chat.CompactScroll.ScrollableHeight);
        Assert.AreEqual(longReply, chat.CompactReply.Text);
        var scrollBar = (System.Windows.Controls.Primitives.ScrollBar)chat.CompactScroll.Template
            .FindName("PART_VerticalScrollBar", chat.CompactScroll);
        var track = (System.Windows.Controls.Primitives.Track)scrollBar.Template.FindName("PART_Track", scrollBar);
        Assert.AreEqual(Orientation.Vertical, track.Orientation);
        Assert.IsGreaterThan(0d, track.Thumb.ActualHeight);
        Assert.IsLessThan(track.ActualHeight, track.Thumb.ActualHeight);
        chat.CompactScroll.ScrollToEnd();
        chat.CompactScroll.UpdateLayout();
        Assert.IsGreaterThan(0d, chat.CompactScroll.VerticalOffset);
        chat.CompactScroll.ScrollToVerticalOffset(chat.CompactScroll.ScrollableHeight / 2);
        chat.CompactScroll.UpdateLayout();
        double readingPosition = chat.CompactScroll.VerticalOffset;
        chat.MessageBoxInput.Text = "我读到这里了";
        CheckLayout(chat);
        Assert.AreEqual(readingPosition, chat.CompactScroll.VerticalOffset, 1d);
        chat.MessageBoxInput.Clear();

        chat.SetBubbleMode(true, greeting);
        Assert.AreEqual(shortHeight, CheckLayout(chat), 1d);
        chat.MessageBoxInput.Text = "第一句已经读完。\n第二句我有问题。\n想再问你一下。";
        Assert.IsGreaterThan(shortHeight, CheckLayout(chat));
        Assert.IsTrue(chat.SendButton.IsEnabled);
        Assert.AreNotEqual(Visibility.Visible, chat.CompactPlaceholder.Visibility);
        chat.SetBubbleMode(false);
        Assert.AreEqual(480d, chat.Width);
        Assert.AreEqual(525d, chat.Height);
        StringAssert.Contains(chat.MessageBoxInput.Text, "第二句我有问题。");
    }

    [STATestMethod]
    public void SwitchingModesDuringARequestDoesNotResendOrClearNewInput()
    {
        using var fixture = new ChatFixture();
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        var chat = fixture.Window;
        chat.SetBubbleMode(true);
        var spoken = new List<string>();
        chat.Replied += spoken.Add;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Handler.HoldResponse = release.Task;
        chat.MessageBoxInput.Text = "第一段怎么读？";
        var pending = chat.SubmitAsync();
        try
        {
            Assert.IsFalse(pending.IsCompleted);
            chat.SetBubbleMode(false);
            chat.MessageBoxInput.Text = "我还想接着问";
            chat.SetBubbleMode(true);
            ChatFixture.Wait(chat.SubmitAsync());
            chat.CloseBubbleButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        finally
        {
            release.TrySetResult();
            ChatFixture.Wait(pending);
        }
        Assert.HasCount(1, fixture.Handler.Requests);
        Assert.AreEqual("我还想接着问", chat.MessageBoxInput.Text);
        Assert.AreEqual("保存偏好，开始计时。", chat.CompactReply.Text);
        Assert.AreEqual(chat.CompactReply.Text, spoken.Single());
        fixture.Send("接着聊");
        Assert.HasCount(2, fixture.Handler.Requests);
        StringAssert.Contains(fixture.Handler.Requests[1], "第一段怎么读？");
        StringAssert.Contains(fixture.Handler.Requests[1], spoken[0]);
    }

    [STATestMethod]
    public void FailedSendLeavesARetryableDraftAndAnExplanationInTheBubble()
    {
        using var fixture = new ChatFixture();
        var chat = fixture.Window;
        chat.SetBubbleMode(true);
        fixture.Send("怎样开始学习物理？");
        StringAssert.Contains(chat.CompactReply.Text, "DeepSeek");
        Assert.AreEqual("怎样开始学习物理？", chat.MessageBoxInput.Text);
        Assert.IsTrue(chat.SendButton.IsEnabled);
        Assert.IsEmpty(fixture.Handler.Requests);
    }

    [STATestMethod]
    public void CompactPreferenceRequestStillNeedsAnExplicitConfirmation()
    {
        using var fixture = new ChatFixture();
        var chat = fixture.Window;
        chat.SetBubbleMode(true);
        fixture.Send("记住：我喜欢下午背单词");
        Assert.AreEqual(Visibility.Visible, chat.PreferenceCard.Visibility);
        Assert.IsEmpty(fixture.Settings.Preferences);
        CheckLayout(chat, "pet-bubble-confirmation.png");
        Assert.IsTrue(chat.CompactTurn.IsAncestorOf(chat.SavePreferenceButton));
        chat.SetBubbleMode(false);
        chat.SetBubbleMode(true);
        chat.SavePreferenceButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        CollectionAssert.AreEqual(new[] { "我喜欢下午背单词" }, fixture.Settings.Preferences);
        Assert.AreEqual(Visibility.Collapsed, chat.PreferenceCard.Visibility);
        Assert.AreEqual(fixture.LastBubble, chat.CompactReply.Text);
    }

    [TestMethod]
    [DataRow(true, Key.Enter, ModifierKeys.None, false, true)]
    [DataRow(true, Key.Enter, ModifierKeys.Shift, false, false)]
    [DataRow(true, Key.Enter, ModifierKeys.None, true, false)]
    [DataRow(true, Key.ImeProcessed, ModifierKeys.None, false, false)]
    [DataRow(false, Key.Enter, ModifierKeys.None, false, false)]
    [DataRow(false, Key.Enter, ModifierKeys.Control, false, true)]
    public void CompositionAndLineBreaksDoNotSubmit(bool compact, Key key, ModifierKeys modifiers, bool composing, bool sends)
        => Assert.AreEqual(sends, StudyPetChatWindow.ShouldSubmit(compact, key, modifiers, composing));

    private static double CheckLayout(StudyPetChatWindow chat, string? preview = null)
    {
        var root = (FrameworkElement)chat.Content;
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        // Allow WPF to measure wrapped text and settle any deferred height update.
        chat.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        var size = new Size(chat.Width, chat.Height);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        chat.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        size = new Size(chat.Width, chat.Height);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        Rect Bounds(FrameworkElement control) => control.TransformToAncestor(root).TransformBounds(new Rect(control.RenderSize));
        foreach (var control in new FrameworkElement[] { chat.CompactScroll, chat.MessageBoxInput, chat.SendButton,
                     chat.PlayButton, chat.ExpandChatButton, chat.CloseBubbleButton })
        {
            var bounds = Bounds(control);
            Assert.IsTrue(control.IsVisible && bounds.Width > 0 && bounds.Height > 0 && new Rect(size).Contains(bounds), control.Name);
        }
        Assert.IsTrue(Bounds(chat.PlayButton).Right <= Bounds(chat.ExpandChatButton).Left);
        Assert.IsTrue(Bounds(chat.CompactScroll).Bottom <= Bounds(chat.MessageBoxInput).Top + 1);
        Assert.IsTrue(Bounds(chat.MessageBoxInput).Right <= Bounds(chat.SendButton).Left + 1);
        Assert.IsTrue(chat.CompactReply.IsVisible && chat.CompactReply.ActualHeight > 0);
        if (preview is not null && Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_PET_QA") == "1")
            RenderPreview(root, size, preview);
        return size.Height;
    }

    private static void RenderPreview(FrameworkElement root, Size size, string preview)
    {
        const double scale = 1.5;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var directory = Directory.CreateDirectory(Path.Combine(TestProjectFiles.Root, "artifacts", "scene-integration", "render"));
        using var file = File.Create(Path.Combine(directory.FullName, preview));
        encoder.Save(file);
    }
}

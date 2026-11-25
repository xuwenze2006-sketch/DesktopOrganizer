using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
        CheckLayout(chat);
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

    private static void CheckLayout(StudyPetChatWindow chat)
    {
        var root = (FrameworkElement)chat.Content;
        var size = new Size(chat.Width, chat.Height);
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        root.Measure(size);
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        foreach (var control in new FrameworkElement[] { chat.CompactReply, chat.MessageBoxInput, chat.SendButton, chat.PlayButton, chat.ExpandChatButton })
        {
            var bounds = control.TransformToAncestor(root).TransformBounds(new Rect(control.RenderSize));
            Assert.IsTrue(control.IsVisible && bounds.Width > 0 && bounds.Height > 0 && new Rect(size).Contains(bounds), control.Name);
        }
        var play = chat.PlayButton.TransformToAncestor(root).TransformBounds(new Rect(chat.PlayButton.RenderSize));
        var expand = chat.ExpandChatButton.TransformToAncestor(root).TransformBounds(new Rect(chat.ExpandChatButton.RenderSize));
        Assert.IsTrue(play.Right <= expand.Left);
        if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_PET_QA") != "1") return;
        const double scale = 1.5;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var directory = Directory.CreateDirectory(Path.Combine(TestProjectFiles.Root, "artifacts", "scene-integration", "render"));
        using var file = File.Create(Path.Combine(directory.FullName, "pet-bubble-chat.png"));
        encoder.Save(file);
    }
}

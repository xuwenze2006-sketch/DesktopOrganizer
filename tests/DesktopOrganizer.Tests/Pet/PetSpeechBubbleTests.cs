using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PetSpeechBubbleTests
{
    [STATestMethod]
    public void BubbleFitsThePetMonitorAndPointsAtTheCharacterAboveOrBelow()
    {
        var bubble = new PetSpeechBubble();
        var root = new Grid { Children = { bubble } };
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        var work = new Rect(480, 40, 190, 350);
        var pet = new Rect(625, 217, 40, 55);
        bubble.Present("到了看例题的时间，先从上次标记的那一页开始。", pet, work);
        Assert.AreEqual(Visibility.Visible, bubble.Visibility);
        Assert.IsFalse(bubble.ReplyText.IsHitTestVisible);
        Assert.IsFalse(bubble.Focusable);
        var bounds = Bounds(bubble);
        Assert.IsTrue(work.Contains(bounds));
        Assert.IsTrue(bounds.Bottom <= pet.Top);
        Assert.IsTrue(bounds.Left + bubble.Tail.Margin.Left + bubble.Tail.Width / 2 >= pet.Left);
        Assert.AreEqual(VerticalAlignment.Bottom, bubble.Tail.VerticalAlignment);

        pet = new Rect(482, work.Top, 40, 55);
        bubble.Reposition(pet, work);
        bounds = Bounds(bubble);
        Assert.IsTrue(work.Contains(bounds));
        Assert.IsTrue(bounds.Top >= pet.Bottom);
        Assert.AreEqual(VerticalAlignment.Top, bubble.Tail.VerticalAlignment);
        Assert.IsTrue(bounds.Left + bubble.Tail.Margin.Left + bubble.Tail.Width / 2 <= pet.Right);
    }

    [STATestMethod]
    public void DesktopHitTestOnlyClaimsTheVisibleReplyButton()
    {
        using var f = new DesktopPetTests.Fixture();
        f.Enable();
        var bubble = f.Window.PetSpeech;
        var root = f.Window.RootGrid;
        bubble.Present("一起读英语吧。", new Rect(300, 230, 48, 56), new Rect(0, 0, 1000, 700));
        f.Measure(1);
        Point reply = CenterOnRoot(bubble.ReplyButton);
        Point text = CenterOnRoot(bubble.ReplyText);
        Assert.IsTrue(f.Hit(reply.X, reply.Y));
        Assert.IsFalse(f.Hit(text.X, text.Y));
        Assert.AreSame(root, root.InputHitTest(text), "气泡的纸面和正文均可穿透，桌面底层仍能收到鼠标。");
        bubble.Dismiss();
        Assert.IsFalse(f.Hit(reply.X, reply.Y));

        Point CenterOnRoot(FrameworkElement element) =>
            element.TranslatePoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2), root);
    }

    [STATestMethod]
    public void RepliesReplaceOneAnotherAndKeepEmojiGraphemesIntact()
    {
        var bubble = new PetSpeechBubble();
        var root = new Grid { Children = { bubble } };
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        var pet = new Rect(60, 100, 40, 55);
        var work = new Rect(0, 0, 480, 320);
        const string family = "👩‍👩‍👦";
        bubble.Present(string.Concat(Enumerable.Repeat(family, 80)), pet, work);
        string preview = bubble.ReplyText.Text;
        StringAssert.EndsWith(preview, "…");
        var elements = StringInfo.GetTextElementEnumerator(preview[..^1]);
        while (elements.MoveNext()) Assert.AreEqual(family, elements.GetTextElement());
        bubble.Present("  先读完这一段。\n\n  然后休息。  ", pet, work);
        Assert.AreEqual("先读完这一段。 然后休息。", bubble.ReplyText.Text);

        root.Visibility = Visibility.Collapsed;
        Assert.AreEqual(Visibility.Collapsed, bubble.Visibility);
        Assert.AreEqual("", bubble.ReplyText.Text);
        root.Visibility = Visibility.Visible;
        Assert.AreEqual(Visibility.Collapsed, bubble.Visibility);
    }

    private static Rect Bounds(PetSpeechBubble bubble) =>
        new(bubble.Margin.Left, bubble.Margin.Top, bubble.Width, bubble.Height);
}

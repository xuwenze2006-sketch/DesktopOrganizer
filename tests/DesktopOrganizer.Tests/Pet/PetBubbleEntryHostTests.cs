using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PetBubbleEntryHostTests
{
    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void BothReplyEntrypointsOpenOneEditorAndFullChatKeepsItsDraft(bool fromReplyButton)
    {
        using var f = new DesktopPetTests.Fixture();
        f.Set("_isAttachedToDesktop", true);
        f.Enable();
        var presentations = new List<StudyPetChatWindow>();
        f.Window.PresentPetChat = presentations.Add;
        try
        {
            if (fromReplyButton)
            {
                f.Invoke("ShowPetSpeech", "今天想先学什么？");
                f.Window.PetSpeech.ReplyButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            else
            {
                f.BeginFakeDrag(new Point(230, 300), new Point(280, 320));
                f.Set("_desktopPetDragCharacter", true);
                ReleasePet();
                Assert.IsEmpty(presentations, "拖动换位置应保留原有行为。");
                f.Set("_isDesktopPetDragging", true);
                f.Set("_desktopPetDragCharacter", true);
                ReleasePet();
            }

            Assert.HasCount(1, presentations);
            var editor = presentations[0];
            Assert.IsTrue(editor.IsBubbleMode);
            Assert.AreEqual(Visibility.Collapsed, f.Window.PetSpeech.Visibility);
            if (fromReplyButton) Assert.AreEqual("今天想先学什么？", editor.CompactReply.Text);
            editor.MessageBoxInput.Text = "先复习英语，接着";

            var menu = f.Pet.ContextMenu.Items.OfType<MenuItem>().Single(i => i.Header is "和我聊聊…");
            menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.HasCount(2, presentations);
            Assert.AreSame(editor, presentations[1]);
            Assert.IsFalse(editor.IsBubbleMode);
            Assert.AreEqual("先复习英语，接着", editor.MessageBoxInput.Text);
            Assert.AreEqual(IntPtr.Zero, new WindowInteropHelper(editor).Handle);
        }
        finally
        {
            presentations.FirstOrDefault()?.Close();
            f.Window.DisposeFocusCountdown();
        }

        void ReleasePet() => f.Pet.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
    }
}

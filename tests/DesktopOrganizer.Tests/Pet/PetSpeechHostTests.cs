using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PetSpeechHostTests
{
    [TestMethod]
    public void EachPersonalityHasItsOwnVoiceAndKeepsTheSameStudyFacts()
    {
        var profiles = Enum.GetValues<PetTemperament>()
            .Select(t => new PetPersonality(t, "专属人设示例")).ToArray();
        var openings = new HashSet<string>();
        var greetings = new HashSet<string>();
        foreach (var profile in profiles)
        {
            var opening = profile.RoundStarted(false, 13, "错题复习");
            openings.Add(opening);
            greetings.Add(profile.Greeting());
            StringAssert.Contains(opening, "13 分钟");
            StringAssert.Contains(opening, "错题复习");
            StringAssert.Contains(profile.RoundStarted(true, 5, null), "5 分钟");
            StringAssert.Contains(profile.Touch(FocusCountdownState.Running, false, "07:21", null, false), "07:21");
            Assert.AreNotEqual(profile.RoundCompleted(true), profile.RoundCompleted(false));
            Assert.IsFalse(profile.ChatStyle.Contains(profile.Description, StringComparison.Ordinal));
        }
        Assert.HasCount(3, openings);
        Assert.HasCount(3, greetings);
    }

    [STATestMethod]
    public void TouchReplyFollowsThePetAndPauseOrHideClearsIt()
    {
        using var f = new DesktopPetTests.Fixture();
        f.Enable();
        f.Invoke("SetDesktopPetPosition", 300d, 220d, true);
        var touch = DesktopPetTests.SubmenuCommands(f.Pet.ContextMenu, "互动动作").Single(item => item.Header is "摸摸头");
        touch.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var bubble = f.Window.PetSpeech;
        Assert.IsTrue(bubble.IsVisible);
        string answer = bubble.ReplyText.Text;
        Assert.IsFalse(string.IsNullOrWhiteSpace(answer));
        var position = bubble.Margin;
        f.Invoke("SetDesktopPetPosition", 375d, 270d, false);
        Assert.AreEqual(position.Left + 75d, bubble.Margin.Left, 0.1d);
        Assert.AreEqual(position.Top + 50d, bubble.Margin.Top, 0.1d);
        Assert.AreEqual(answer, bubble.ReplyText.Text);

        f.Set("_organizerPaused", true);
        f.Invoke("UpdateDesktopPetVisibility");
        Assert.AreEqual(Visibility.Collapsed, bubble.Visibility);
        Assert.AreEqual("", bubble.ReplyText.Text);
        f.Set("_organizerPaused", false);
        f.Invoke("UpdateDesktopPetVisibility");
        Assert.AreEqual(Visibility.Collapsed, bubble.Visibility);
        touch.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.IsTrue(bubble.IsVisible);
        f.Invoke("SetDesktopPetVisible", false);
        Assert.AreEqual(Visibility.Collapsed, bubble.Visibility);
        Assert.AreEqual("", bubble.ReplyText.Text);
    }

    [STATestMethod]
    public void StartingTheAdoptedTaskSpeaksItsTitleAndRealDuration()
    {
        using var f = new DesktopPetTests.Fixture(new ManualFocusTimeProvider());
        f.Enable(DesktopPetCatalog.SunsetDuoId);
        f.Invoke("SetDesktopPetPosition", 360d, 300d, true);
        try
        {
            var study = f.Field<StudyDayCoordinator>("_studyDay");
            var slot = new StudyBlock("listening", "英语听力跟读", 480, 25);
            study.ReplaceDraft(study.Current with { Windows = [new(480, 505)], Blocks = [slot] });
            study.Adopt();
            f.Window.StudyNextButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual(slot.Id, f.Field<FocusWorkspaceController>("_focusWorkspace").Active?.PlanBlockId);
            var bubble = f.Window.PetSpeech;
            Assert.IsTrue(bubble.IsVisible);
            StringAssert.Contains(bubble.ReplyText.Text, slot.Title);
            StringAssert.Contains(bubble.ReplyText.Text, "25");
            if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_PET_QA") == "1")
                RenderSpeech(f);
        }
        finally { f.Window.DisposeFocusCountdown(); }
    }

    private static void RenderSpeech(DesktopPetTests.Fixture f)
    {
        f.Measure(1);
        var root = f.Window.RootGrid;
        var bubble = f.Window.PetSpeech;
        var bounds = f.Pet.TransformToAncestor(root).TransformBounds(f.Pet.CharacterBounds);
        bounds.Union(bubble.TransformToAncestor(root).TransformBounds(new Rect(bubble.RenderSize)));
        bounds.Inflate(14, 14);
        bounds.Intersect(new Rect(root.RenderSize));
        const int scale = 2;
        var bitmap = new RenderTargetBitmap((int)root.ActualWidth * scale, (int)root.ActualHeight * scale,
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root);
        int x = (int)Math.Floor(bounds.Left * scale);
        int y = (int)Math.Floor(bounds.Top * scale);
        var crop = new CroppedBitmap(bitmap, new Int32Rect(x, y,
            (int)Math.Ceiling(bounds.Right * scale) - x, (int)Math.Ceiling(bounds.Bottom * scale) - y));
        var directory = Directory.CreateDirectory(Path.Combine(TestProjectFiles.Root, "artifacts/scene-integration/render"));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(crop));
        using var stream = File.Create(Path.Combine(directory.FullName, "pet-speech.png"));
        encoder.Save(stream);
    }
}

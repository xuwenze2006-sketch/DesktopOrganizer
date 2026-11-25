using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PetCompanionMotionTests
{
    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RealFocusTransitionsOpenPauseResumeAndNaturallyCloseTheBook(bool fromPlan)
    {
        var clock = new ManualFocusTimeProvider();
        using var f = new DesktopPetTests.Fixture(clock);
        var pet = f.Pet;
        pet.AnimateCompanion = true;
        f.Enable("black-haired");
        try
        {
            if (fromPlan)
            {
                var study = f.Field<StudyDayCoordinator>("_studyDay");
                study.ReplaceDraft(study.Current with
                {
                    Windows = [new(480, 505)], Blocks = [new("reading", "课文跟读", 480, 25)]
                });
                study.Adopt();
                Click(f.Window.StudyNextButton);
            }
            else Click(f.Window.Focus25Button);
            Reach(pet, "readOpen");
            Reach(pet, "readLoop");
            Reach(pet, "readTurn");
            Reach(pet, "readLoop");
            Click(f.Window.FocusPauseButton);
            Reach(pet, "readPaused");
            clock.Advance(TimeSpan.FromMinutes(40));
            f.Window.RefreshFocusCountdown();
            for (int i = 0; i < 8; i++) pet.AdvanceAnimation();
            Assert.AreEqual("readPaused", pet.CurrentClip);
            Click(f.Window.FocusPauseButton);
            Reach(pet, "readLoop");
            clock.Advance(TimeSpan.FromMinutes(25));
            f.Window.RefreshFocusCountdown();
            Reach(pet, "readClose");
            Reach(pet, "stretch");
            Reach(pet, "idle");
            Click(f.Window.FocusNextBreakButton);
            Assert.IsTrue(f.Field<FocusCountdown>("_focusCountdown").IsBreak);
            Assert.IsFalse(pet.CurrentClip.StartsWith("read", StringComparison.Ordinal));
        }
        finally { f.Window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void EarlyEndAndRestoringThePetUseTheActualTimerState()
    {
        using var f = new DesktopPetTests.Fixture(new ManualFocusTimeProvider());
        f.Pet.AnimateCompanion = true;
        f.Enable("pixelpaws");
        try
        {
            Click(f.Window.Focus25Button);
            f.Invoke("SetDesktopPetCharacter", "black-haired");
            Reach(f.Pet, "readLoop");
            f.Invoke("SetDesktopPetVisible", false);
            Click(f.Window.FocusPauseButton);
            f.Invoke("SetDesktopPetVisible", true);
            Reach(f.Pet, "readPaused");
            Click(f.Window.FocusResetButton);
            Click(f.Window.FocusResetButton);
            Assert.AreEqual(FocusCountdownState.Idle, f.Field<FocusCountdown>("_focusCountdown").State);
            Reach(f.Pet, "readClose");
            for (int i = 0; i < 40 && f.Pet.CurrentClip != "idle"; i++)
            {
                Assert.AreNotEqual("stretch", f.Pet.CurrentClip);
                f.Pet.AdvanceAnimation();
            }
            Assert.AreEqual("idle", f.Pet.CurrentClip);
        }
        finally { f.Window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void HighFiveInChatOnlyCompletesOnThePresentedPalmAndLeavesTheDraft(bool compact)
    {
        using var f = new DesktopPetTests.Fixture(new ManualFocusTimeProvider());
        var pet = f.Pet;
        pet.AnimateCompanion = true;
        f.Enable("black-haired");
        if (!compact)
        {
            pet.SetSceneEnabled(true);
            pet.SetComposition("tiananmen", .75, -30, 16);
            f.Measure(1);
        }
        f.Set("_isAttachedToDesktop", true);
        var shown = new List<StudyPetChatWindow>();
        f.Window.PresentPetChat = shown.Add;
        f.Invoke("OpenPetChat", compact, "");
        var chat = shown.Single();
        try
        {
            chat.MessageBoxInput.Text = "击掌";
            StudyPetChatTests.ChatFixture.Wait(chat.SubmitAsync());
            StringAssert.Contains(chat.CompactReply.Text, "掌心");
            Reach(pet, "highFiveHold");
            Assert.IsTrue(pet.IsAwaitingHighFive);
            chat.MessageBoxInput.Text = "我还想问点别的";
            int presentationsBeforeTap = shown.Count;
            var body = pet.CharacterBounds;
            f.Invoke("TapDesktopPet", new Point(body.Left + body.Width * .5, body.Top + body.Height * .72));
            Assert.IsTrue(pet.IsAwaitingHighFive);
            StringAssert.Contains(chat.CompactReply.Text, "掌心");
            Assert.IsFalse(pet.TryHighFive(new Point(body.Left, body.Top)));
            // Pixel (157, 86) is in the palm on the actual 256px hold artwork.
            Point hand = new(body.X + body.Width * 157.5 / 256, body.Y + body.Height * 86.5 / 256);
            Assert.IsTrue(pet.HighFivePalmBounds.Contains(hand));
            Assert.IsTrue(pet.ContainsCharacterPoint(hand), "碰掌中心必须落在当前角色的实际图像上。");
            f.Invoke("TapDesktopPet", hand);
            Assert.IsFalse(pet.IsAwaitingHighFive);
            StringAssert.Contains(chat.CompactReply.Text, "啪");
            Assert.AreEqual("我还想问点别的", chat.MessageBoxInput.Text);
            Assert.HasCount(presentationsBeforeTap, shown, "碰掌不应再次打开聊天框。");
            Assert.IsFalse(pet.TryHighFive(hand));
            Reach(pet, "highFiveLower");
            Reach(pet, "idle");
            chat.MessageBoxInput.Text = "击掌";
            StudyPetChatTests.ChatFixture.Wait(chat.SubmitAsync());
            Reach(pet, "highFiveHold");
            Reach(pet, "highFiveLower");
            Assert.IsFalse(pet.IsAwaitingHighFive);
            StringAssert.Contains(chat.CompactReply.Text, "收");
        }
        finally { chat.Close(); f.Window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void TimersDragsAndCharacterSwitchesDuringAHighFiveRestoreTheRightPose()
    {
        using var f = new DesktopPetTests.Fixture();
        var pet = f.Pet;
        pet.AnimateCompanion = true;
        f.Enable("black-haired");
        pet.SetStudyPose(FocusCountdownState.Running, false);
        Reach(pet, "readLoop");
        Assert.IsTrue(pet.BeginHighFive(PetTemperament.Playful));
        Reach(pet, "highFivePlayfulRaise");
        Reach(pet, "highFiveHold");
        Assert.IsTrue(pet.BeginHighFive(PetTemperament.Playful));
        Assert.AreEqual("highFiveHold", pet.CurrentClip);
        pet.SetStudyPose(FocusCountdownState.Paused, false);
        Reach(pet, "readPaused");
        Assert.IsTrue(pet.BeginHighFive(PetTemperament.Focused));
        Reach(pet, "highFiveHold");
        pet.SetDragging(true);
        Assert.IsFalse(pet.IsAwaitingHighFive);
        Assert.AreEqual("raisedStart", pet.CurrentClip);
        pet.SetDragging(false);
        Reach(pet, "readPaused");
        Assert.IsTrue(pet.BeginHighFive(PetTemperament.Gentle));
        Reach(pet, "highFiveHold");
        pet.SetCharacter("pink-haired");
        Assert.IsFalse(pet.IsAwaitingHighFive);
        Assert.IsFalse(pet.BeginHighFive(PetTemperament.Gentle));
        Assert.AreEqual("idle", pet.CurrentClip);
    }

    [STATestMethod]
    public void HiddenCompanionDoesNotClaimContactAndOtherCharactersKeepTheirWave()
    {
        using var f = new DesktopPetTests.Fixture();
        f.Enable("black-haired");
        f.Set("_isAttachedToDesktop", true);
        var shown = new List<StudyPetChatWindow>();
        f.Window.PresentPetChat = shown.Add;
        f.Invoke("OpenPetChat", false, "");
        var chat = shown.Single();
        try
        {
            f.Invoke("SetDesktopPetVisible", false);
            chat.MessageBoxInput.Text = "击掌";
            StudyPetChatTests.ChatFixture.Wait(chat.SubmitAsync());
            Assert.IsFalse(chat.HasHighFiveInvitation || f.Pet.IsAwaitingHighFive);
            StringAssert.Contains(chat.CompactReply.Text, "显示");
            Assert.IsFalse(chat.CompactReply.Text.Contains("啪", StringComparison.Ordinal));
            f.Invoke("ApplyDesktopPetSelection", "pixelpaws", true, false);
            chat.MessageBoxInput.Text = "击掌";
            StudyPetChatTests.ChatFixture.Wait(chat.SubmitAsync());
            Assert.IsFalse(chat.HasHighFiveInvitation);
            Assert.AreEqual("wave", f.Pet.CurrentClip);
            StringAssert.Contains(chat.CompactReply.Text, "啪");
        }
        finally { chat.Close(); f.Window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void StartingOrFinishingABreakLeavesTheOfferedPalmClickable()
    {
        var clock = new ManualFocusTimeProvider();
        using var f = new DesktopPetTests.Fixture(clock);
        f.Pet.AnimateCompanion = true;
        f.Enable("black-haired");
        f.Set("_isAttachedToDesktop", true);
        var shown = new List<StudyPetChatWindow>();
        f.Window.PresentPetChat = shown.Add;
        f.Invoke("OpenPetChat", true, "");
        var chat = shown.Single();
        try
        {
            OfferPalm();
            Click(f.Window.FocusBreakButton);
            var countdown = f.Field<FocusCountdown>("_focusCountdown");
            Assert.IsTrue(countdown.IsBreak && countdown.State == FocusCountdownState.Running);
            HitPalm();
            Reach(f.Pet, "idle");
            clock.Advance(countdown.Duration - TimeSpan.FromSeconds(1));
            f.Window.RefreshFocusCountdown();
            OfferPalm();
            clock.Advance(TimeSpan.FromSeconds(1));
            f.Window.RefreshFocusCountdown();
            Assert.AreEqual(FocusCountdownState.Completed, countdown.State);
            HitPalm();
        }
        finally { chat.Close(); f.Window.DisposeFocusCountdown(); }

        void OfferPalm()
        {
            chat.MessageBoxInput.Text = "击掌";
            StudyPetChatTests.ChatFixture.Wait(chat.SubmitAsync());
            Reach(f.Pet, "highFiveHold");
        }
        void HitPalm()
        {
            Assert.IsTrue(f.Pet.IsAwaitingHighFive && chat.HasHighFiveInvitation);
            f.Invoke("TapDesktopPet", PalmCenter(f.Pet));
            StringAssert.Contains(chat.CompactReply.Text, "啪");
            Assert.AreEqual("highFiveHit", f.Pet.CurrentClip);
        }
    }

    [STATestMethod]
    [DataRow("覆盖掌心", true)]
    [DataRow("最大化", true)]
    [DataRow("远离掌心", false)]
    public void FullChatMovesOutOfTheWayWhenItsWindowCoversThePalm(string placement, bool shouldMove)
    {
        using var f = new DesktopPetTests.Fixture();
        f.Pet.AnimateCompanion = true;
        f.Enable("black-haired");
        f.Set("_isAttachedToDesktop", true);
        var shown = new List<StudyPetChatWindow>();
        f.Window.PresentPetChat = shown.Add;
        f.Invoke("OpenPetChat", false, "");
        var chat = shown.Single();
        try
        {
            var palm = f.Pet.TransformToAncestor(f.Window.RootGrid).TransformBounds(f.Pet.HighFivePalmBounds);
            chat.Left = (double.IsFinite(f.Window.Left) ? f.Window.Left : 0) + palm.Left - 12;
            chat.Top = (double.IsFinite(f.Window.Top) ? f.Window.Top : 0) + palm.Top - 12;
            if (placement == "远离掌心") chat.Left = chat.Left + palm.Width + 50;
            if (placement == "最大化")
            {
                chat.Left = chat.Left + palm.Width + 50;
                chat.WindowState = WindowState.Maximized;
            }
            chat.MessageBoxInput.Text = "没写完的消息";
            var highFive = chat.PlayButton.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "击掌"));
            highFive.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.AreEqual(shouldMove, chat.IsBubbleMode);
            Assert.AreEqual("没写完的消息", chat.MessageBoxInput.Text);
            Reach(f.Pet, "highFiveHold");
            f.Invoke("TapDesktopPet", PalmCenter(f.Pet));
            StringAssert.Contains(chat.CompactReply.Text, "啪");
            if (shouldMove)
            {
                chat.ExpandChatButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.IsFalse(chat.IsBubbleMode);
                Assert.AreEqual(placement == "最大化" ? WindowState.Maximized : WindowState.Normal, chat.WindowState);
                Assert.AreEqual("没写完的消息", chat.MessageBoxInput.Text);
            }
        }
        finally { chat.Close(); f.Window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void ReducedMotionKeepsThePausedBookmarkAndTheClickablePalm()
    {
        using var f = new DesktopPetTests.Fixture();
        var pet = f.Pet;
        pet.AnimateCompanion = false;
        f.Enable("black-haired");
        pet.SetStudyPose(FocusCountdownState.Running, false);
        Assert.AreEqual("readLoop", pet.CurrentClip);
        for (int i = 0; i < 20; i++) pet.AdvanceAnimation();
        Assert.AreEqual("readLoop", pet.CurrentClip);
        pet.SetStudyPose(FocusCountdownState.Paused, false);
        Assert.AreEqual("readPaused", pet.CurrentClip);
        Assert.IsTrue(pet.BeginHighFive(PetTemperament.Gentle));
        Assert.AreEqual("highFiveHold", pet.CurrentClip);
        Assert.IsTrue(pet.TryHighFive(PalmCenter(pet)));
        Assert.AreEqual("readPaused", pet.CurrentClip);
        Assert.IsTrue(pet.BeginHighFive(PetTemperament.Focused));
        Reach(pet, "readPaused");
        Assert.IsFalse(pet.IsAwaitingHighFive);
    }

    [STATestMethod]
    public void PackagedCompanionClipsHaveVisibleTransparentArtworkAndDistinctReadingAndPalmPoses()
    {
        // Loading through the app's normal pack URI also checks packaging, cell bounds and the alpha mask used for hit testing.
        using var f = new DesktopPetTests.Fixture();
        f.Enable("black-haired");
        (string Clip, string Label, Index Frame)[] poses =
        [
            ("readOpen", "翻开书", ^2), ("readLoop", "陪读", 0), ("readTurn", "翻页", 1), ("readPaused", "暂停夹书", 0),
            ("readClose", "合上书", ^2), ("stretch", "伸懒腰", 1), ("highFiveHold", "等你碰掌", 0), ("highFiveHit", "击掌", 0)
        ];
        foreach (string name in poses.Select(p => p.Clip).Concat(["highFiveRaise", "highFivePlayfulRaise", "highFiveLower"]))
        {
            var clip = VPetAnimation.GetClip("black-haired", name);
            Assert.IsNotEmpty(clip.Frames, name);
            Assert.AreEqual(clip.Frames.Length, clip.Milliseconds.Length);
            Assert.IsTrue(clip.Milliseconds.All(ms => ms > 0), name);
            foreach (var frame in clip.Frames)
            {
                Assert.AreEqual(256, frame.Image.PixelWidth, name);
                Assert.AreEqual(256, frame.Image.PixelHeight, name);
                Assert.AreEqual(256 * 256, frame.Alpha.Length);
                Assert.IsTrue(frame.Alpha.Count(a => a > 32) > 1000, $"{name} 需要可见角色。");
                Assert.IsTrue(frame.Alpha.Count(a => a == 0) > 8000, $"{name} 四周应保留透明背景。");
            }
        }
        var fingerprints = poses.Select(pose =>
        {
            var source = VPetAnimation.GetClip("black-haired", pose.Clip).Frames[pose.Frame].Image;
            var pixels = new byte[source.PixelWidth * source.PixelHeight * 4];
            new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, source.PixelWidth * 4, 0);
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels));
        });
        Assert.HasCount(poses.Length, fingerprints.Distinct().ToArray(), "每个关键姿势都需要独立画面，包括等掌和碰掌。");
        if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_PET_QA") == "1") RenderPoses(poses);
    }

    private static void RenderPoses((string Clip, string Label, Index Frame)[] poses)
    {
        const int columns = 4, caption = 28;
        const double scale = 1.5;
        double side = DesktopPetWidget.GetCharacterSize("black-haired");
        int width = (int)side * columns, height = ((int)side + caption) * 2;
        var visual = new DrawingVisual();
        using (var painter = visual.RenderOpen())
        {
            painter.DrawRectangle(new SolidColorBrush(Color.FromRgb(240, 243, 237)), null, new Rect(0, 0, width, height));
            for (int i = 0; i < poses.Length; i++)
            {
                double x = (i % columns) * side, y = (i / columns) * (side + caption);
                var (clip, labelText, frame) = poses[i];
                painter.DrawImage(VPetAnimation.GetClip("black-haired", clip).Frames[frame].Image, new Rect(x, y, side, side));
                var label = new FormattedText(labelText, CultureInfo.GetCultureInfo("zh-CN"),
                    FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 13, Brushes.DarkSlateGray, scale);
                painter.DrawText(label, new Point(x + (side - label.Width) / 2, y + side));
            }
        }
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale,
            PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var directory = Directory.CreateDirectory(Path.Combine(TestProjectFiles.Root, "artifacts/scene-integration/render"));
        using var output = File.Create(Path.Combine(directory.FullName, "black-haired-companion-motions.png"));
        encoder.Save(output);
    }

    private static Point PalmCenter(DesktopPetWidget pet)
    {
        var palm = pet.HighFivePalmBounds;
        return new Point(palm.Left + palm.Width / 2, palm.Top + palm.Height / 2);
    }

    private static void Reach(DesktopPetWidget pet, string expected)
    {
        for (int i = 0; i < 200 && pet.CurrentClip != expected; i++) pet.AdvanceAnimation();
        Assert.AreEqual(expected, pet.CurrentClip, $"桌宠应能进入 {expected}。");
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}

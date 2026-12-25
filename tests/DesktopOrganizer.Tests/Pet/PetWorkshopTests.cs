using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.Json;
using ChatFixture = DesktopOrganizer.Tests.StudyPetChatTests.ChatFixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PetWorkshopTests
{
    [STATestMethod]
    public void Rehearsal_ConnectsFollowUpsWithoutChangingDesktopOrSendingAnything()
    {
        using var f = new Workshop();
        var p = f.Picker;
        Assert.IsFalse(p.ApplyButton.IsDefault);
        int applied = 0;
        p.ApplyRequested += () => applied++;
        p.RehearsalInput.Text = "可以挥挥手吗？";
        Click(p.RehearseButton);
        Assert.AreEqual("wave", f.Pet.CurrentClip);
        Assert.IsEmpty(p.RehearsalInput.Text);
        var first = p.RehearsalReply.Text;
        p.SearchBox.Text = "小黑猫";
        p.RunRehearsal("再来一次");
        Assert.AreNotEqual(first, p.RehearsalReply.Text);
        p.RunRehearsal("停一下");
        Assert.AreEqual("idle", f.Pet.CurrentClip);
        p.RunRehearsal("我今天有点累");
        Assert.AreEqual(PetPersonality.Default.Listen(), p.RehearsalReply.Text);
        p.RunRehearsal("帮我排个学习计划");
        StringAssert.Contains(p.RehearsalReply.Text, "桌面");
        Assert.IsFalse(p.HasUnappliedChanges);
        Assert.AreEqual(0, applied);
        Assert.IsEmpty(f.Reader.Messages);
    }

    [STATestMethod]
    public void Rehearsal_VoiceAndTemperamentStayInDraftAndRestoreStopsAnyPlayback()
    {
        using var f = new Workshop();
        var p = f.Picker;
        p.RehearsalPersona.SelectedValue = PetTemperament.Playful;
        p.ReadReplies.IsChecked = true;
        Assert.IsTrue(p.HasUnappliedChanges);
        Assert.IsFalse(f.Saved.ReadRepliesAloud);
        Assert.IsEmpty(f.Reader.Messages);
        p.RunRehearsal("你好");
        Assert.AreEqual(new PetPersonality(PetTemperament.Playful, "").Greeting(), f.Reader.Messages.Single());
        Assert.IsTrue(f.Pet.Speaking);
        Assert.AreEqual("停止", p.SampleVoice.Content);
        var old = f.Reader.Completed!;
        p.RunRehearsal("醒醒");
        old("旧错误");
        Assert.IsTrue(f.Pet.Speaking);
        Assert.AreNotEqual("旧错误", p.RehearsalReply.Text);
        Click(p.RestoreCompositionButton);
        Assert.IsFalse(f.Pet.Speaking);
        Assert.IsFalse(p.HasUnappliedChanges);
        Assert.AreEqual(PetTemperament.Gentle, p.RehearsalPersona.SelectedValue);
        Assert.IsFalse(p.ReadReplies.IsChecked);
        Assert.IsTrue(f.Reader.Stops > 0);
        p.ReadReplies.IsChecked = true;
        p.CopyCompositionTo(f.Saved);
        Assert.IsTrue(JsonSerializer.Deserialize<DesktopPetLayoutInfo>(JsonSerializer.Serialize(f.Saved))!.ReadRepliesAloud);
        Assert.IsFalse(JsonSerializer.Deserialize<DesktopPetLayoutInfo>("{}")!.ReadRepliesAloud);
    }

    [STATestMethod]
    public void Rehearsal_VoiceAloneLeavesDefaultSceneAndPlacementUntouched()
    {
        using var f = new Workshop();
        var p = f.Picker;
        var layout = new DesktopPetLayoutInfo { SceneId = null, CharacterShiftX = 13 };
        p.ReadReplies.IsChecked = true;
        Assert.IsFalse(p.HasAppearanceChanges);
        p.CopyCompositionTo(layout);
        Assert.IsNull(layout.SceneId);
        Assert.AreEqual(13, layout.CharacterShiftX);
        Assert.IsTrue(layout.ReadRepliesAloud);
        Assert.IsTrue(p.RunRehearsal("眨眨眼"));
        Assert.IsTrue(p.RunRehearsal("请停一下！"));
        Assert.HasCount(1, f.Reader.Messages);
        Assert.IsFalse(f.Pet.Speaking);
        Click(p.RestoreCompositionButton);
        StringAssert.Contains(p.VoiceNotice.Text, "离线");
        Assert.IsFalse(p.RepeatAction.IsEnabled);
        p.ShowScene.IsChecked = false;
        Assert.IsTrue(p.HasAppearanceChanges);
        Assert.IsTrue(p.PreviewStage.Width < DesktopPetScene.Size);
    }

    [STATestMethod]
    public void Rehearsal_SwitchingCharacterClearsOldResponseAndReplay()
    {
        using var f = new Workshop();
        f.Picker.ReadReplies.IsChecked = true;
        f.Picker.RunRehearsal("摸摸头");
        var old = f.Reader.Completed!;
        f.Picker.Characters.SelectedValue = "black-haired";
        Assert.IsFalse(f.Pet.Speaking);
        f.Picker.RunRehearsal("再来一次");
        StringAssert.Contains(f.Picker.RehearsalReply.Text, "桌面");
        old("请安装语音");
        Assert.IsFalse(f.Picker.RehearsalReply.Text.Contains("请安装语音"));
        Assert.HasCount(1, f.Reader.Messages);
        Click(f.Picker.SampleVoice);
        f.Reader.Completed!("未安装语音包");
        StringAssert.Contains(f.Picker.VoiceNotice.Text, "未安装语音包");
        Assert.IsFalse(f.Pet.Speaking);
    }

    [STATestMethod]
    public void Workshop_OffersTheNextLineAndKeepsItsContextSeparateFromChat()
    {
        using var f = new Workshop();
        var p = f.Picker;
        p.RunRehearsal("我卡住了");
        StringAssert.Contains(p.NextLineHint.Text, "我做出来了");
        using var chat = new ChatFixture();
        chat.Send("我做出来了");
        Assert.AreEqual(PetPersonality.Default.Celebrate(), chat.LastBubble);
        p.RunRehearsal("我做出来了");
        Assert.AreEqual(PetPersonality.Default.Breakthrough(), p.RehearsalReply.Text);
        StringAssert.Contains(p.NextLineHint.Text, "然后呢");
        p.Characters.SelectedValue = "black-haired";
        Assert.IsFalse(p.RunRehearsal("然后呢"));
        Assert.IsEmpty(chat.Handler.Requests);
    }

    [STATestMethod]
    public void Rehearsal_InputMethodDoesNotSendCandidates()
    {
        Assert.IsTrue(DesktopPetPicker.ShouldRehearse(Key.Enter, ModifierKeys.None, false));
        Assert.IsFalse(DesktopPetPicker.ShouldRehearse(Key.Enter, ModifierKeys.None, true));
        Assert.IsFalse(DesktopPetPicker.ShouldRehearse(Key.ImeProcessed, ModifierKeys.None, false));
        Assert.IsFalse(DesktopPetPicker.ShouldRehearse(Key.Enter, ModifierKeys.Alt, false));
    }

    [STATestMethod]
    [DataRow(920, 690)]
    [DataRow(760, 560)]
    [DataRow(410, 360)]
    [DataRow(920, 360)]
    [DataRow(1120, 810)]
    public void Workshop_ActionsAndPositionRemainReachable(int width, int height)
    {
        using var f = new Workshop("black-haired", width, height);
        var p = f.Picker;
        p.Characters.SelectedValue = "pink-haired";
        if (width < 720) Click(p.PreviewView);
        p.RunRehearsal("挥挥手");
        p.UpdateLayout();
        var viewport = new Rect(0, 0, width, height);
        void Check(FrameworkElement c)
        {
            c.BringIntoView();
            p.UpdateLayout();
            var bounds = c.TransformToAncestor(p).TransformBounds(new Rect(c.RenderSize));
            Assert.IsTrue(c.IsVisible && bounds.Width > 10 && bounds.Height > 8 && viewport.Contains(bounds),
                c.Name + " " + bounds);
            if (c == p.RehearsalInput || c == p.ResetPlacementButton)
                Assert.IsTrue(bounds.Bottom <= p.ApplyButton.TranslatePoint(new Point(), p).Y, c.Name);
        }
        Check(p.ApplyButton);
        Check(p.RestoreCompositionButton);
        Check(p.RehearseButton);
        Check(p.RehearsalInput);
        Check(p.SampleVoice);
        Check(p.ReadReplies);
        if (height >= 640 && width >= 720) Assert.AreEqual(0d, p.PlacementScroll.ScrollableHeight);
        Snapshot(p, width, height, "trial");
        if (p.PositionView.IsVisible) Click(p.PositionView);
        p.UpdateLayout();
        Check(p.CharacterX);
        Check(p.ResetPlacementButton);
        Snapshot(p, width, height, "placement");
        Assert.IsTrue(p.HasUnappliedChanges);
    }

    [STATestMethod]
    public void Temperament_PreservesCustomProfileAndRejectsConcurrentReplacement()
    {
        StudyAssistantSettings settings = new(null);
        settings.SavePersonality(new(PetTemperament.Gentle, "旧设定"));
        settings.SavePersonality(new(PetTemperament.Gentle, "保留这段设定"));
        settings.SetTemperament(PetTemperament.Gentle, PetTemperament.Focused);
        Assert.AreEqual(new PetPersonality(PetTemperament.Focused, "保留这段设定"), settings.Personality);
        Assert.ThrowsExactly<InvalidOperationException>(() => settings.SetTemperament(PetTemperament.Gentle, PetTemperament.Playful));
        Assert.AreEqual(PetTemperament.Focused, settings.Personality.Temperament);
    }

    [STATestMethod]
    public void ChatVoice_SuspendingForTheWorkshopDropsLateRepliesAndResumesOnlyForNewOnes()
    {
        using var chat = new ChatFixture();
        var reader = new Reader();
        var window = chat.Window;
        window.VoiceReader = reader;
        window.SetReplyVoice(true);
        window.ReadVisibleReply("打开作坊前");
        var old = reader.Completed!;
        window.SetReplyVoice(false);
        window.ReadVisibleReply("迟到的回复");
        Assert.AreEqual(1, reader.Stops);
        window.SetReplyVoice(true);
        Assert.HasCount(1, reader.Messages);
        window.ReadVisibleReply("下一轮");
        old("过期错误");
        Assert.AreEqual(Visibility.Visible, window.InterruptVoiceButton.Visibility);
        Assert.AreEqual(Visibility.Collapsed, window.VoiceError.Visibility);
        CollectionAssert.AreEqual(new[] { "打开作坊前", "下一轮" }, reader.Messages);
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ChatVoice_OnlySpeaksWhenEnabledAndVisibleAndStopsOnInterrupt(bool compact)
    {
        using var chat = new ChatFixture();
        var reader = new Reader();
        var window = chat.Window;
        window.VoiceReader = reader;
        window.SetBubbleMode(compact);
        window.SetReplyVoice(true);
        chat.Send("你好");
        Assert.IsEmpty(reader.Messages);
        window.SetReplyVoice(false);
        window.ReadVisibleReply("不朗读");
        Assert.IsEmpty(reader.Messages);
        window.SetReplyVoice(true);
        window.ReadVisibleReply("第一句");
        var previous = reader.Completed!;
        window.ReadVisibleReply("第二句");
        previous("过期");
        Assert.AreEqual(Visibility.Visible, window.InterruptVoiceButton.Visibility);
        Click(window.InterruptVoiceButton);
        Assert.AreEqual(Visibility.Collapsed, window.InterruptVoiceButton.Visibility);
        window.ReadVisibleReply("第三句");
        window.SetReplyVoice(false);
        CollectionAssert.AreEqual(new[] { "第一句", "第二句", "第三句" }, reader.Messages);
        Assert.IsTrue(reader.Stops >= 2);
        Assert.IsEmpty(chat.Handler.Requests);
    }

    private static void Snapshot(DesktopPetPicker picker, int w, int h, string label)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DESKTOPORGANIZER_MATERIAL_QA_DIR"))) return;
        var image = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        image.Render(picker);
        PetLibraryTestEnvironment.SavePickerPreview(image, $"workshop-{label}-{w}x{h}.png");
    }

    private static void Click(System.Windows.Controls.Primitives.ButtonBase b)
    {
        if (b is RadioButton button) button.IsChecked = true;
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    private sealed class Reader : IPetSpeechReader
    {
        public List<string> Messages { get; } = [];
        public Action<string?>? Completed { get; private set; }
        public int Stops { get; private set; }
        public void Speak(string text, Action<string?>? completed = null, Action? started = null)
        {
            Messages.Add(text);
            Completed = completed;
            started?.Invoke();
        }
        public void Stop() => Stops++;
        public void Dispose() => Stop();
    }

    private sealed class Workshop : IDisposable
    {
        public DesktopPetPicker Picker { get; }
        public DesktopPetWidget Pet => Picker.PreviewStage.Children.OfType<DesktopPetWidget>().Single();
        public DesktopPetLayoutInfo Saved { get; } = new() { SceneId = "tree-grass" };
        public Reader Reader { get; } = new();
        private readonly FocusCountdownUiTests.OffscreenSource _source;
        public Workshop(string character = "pixelpaws", int width = 920, int height = 690)
        {
            Picker = new DesktopPetPicker(character, true, true, Saved) { TrialReader = Reader };
            _source = new(Picker);
            Picker.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Picker.Measure(new Size(width, height));
            Picker.Arrange(new Rect(0, 0, width, height));
            Picker.UpdateLayout();
        }
        public void Dispose()
        {
            Picker.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            _source.Dispose();
        }
    }
}

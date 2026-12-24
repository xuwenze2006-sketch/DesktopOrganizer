using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopPetTests
{
    [STATestMethod]
    public void Preferences_UpgradeNullAndInvalidValues_AndRoundTripHiddenPosition()
    {
        using var f = new Fixture();
        Assert.IsFalse(JsonSerializer.Deserialize<AppLayoutData>("{\"Version\":19}")!.DesktopPet.IsVisible);
        Assert.AreEqual(DesktopPetWidget.CatCharacterId,
            JsonSerializer.Deserialize<AppLayoutData>("{\"Version\":19}")!.DesktopPet.CharacterId);
        f.Layout.DesktopPet = null!;
        f.Invoke("NormalizeLayout");
        Assert.IsNotNull(f.Layout.DesktopPet);
        Assert.IsFalse(f.Layout.DesktopPet.IsVisible);
        f.Layout.DesktopPet.X = double.NaN;
        f.Layout.DesktopPet.Y = double.PositiveInfinity;
        f.Invoke("NormalizeLayout");
        Assert.IsNull(f.Layout.DesktopPet.X);
        Assert.IsNull(f.Layout.DesktopPet.Y);
        f.Invoke("SetDesktopPetPosition", 280.5, 321.25, true);
        AppLayoutData restored = LayoutJsonSerializer.Deserialize(JsonSerializer.Serialize(f.Layout)).Layout;
        Assert.IsFalse(restored.DesktopPet.IsVisible);
        Assert.AreEqual(280.5, restored.DesktopPet.X);
        Assert.AreEqual(321.25, restored.DesktopPet.Y);
        foreach (string? id in new string?[] { null, "", "future-character" })
        {
            f.Layout.DesktopPet.CharacterId = id!;
            f.Invoke("NormalizeLayout");
            Assert.AreEqual(DesktopPetWidget.CatCharacterId, f.Layout.DesktopPet.CharacterId);
            Assert.AreEqual(280.5, f.Layout.DesktopPet.X);
        }
    }

    [STATestMethod]
    [DataRow(1.0)]
    [DataRow(1.25)]
    [DataRow(1.5)]
    [DataRow(2.0)]
    public void RenderingAndHitTesting_FollowOpaquePixelsAndDraggedPosition(double scale)
    {
        using var f = new Fixture();
        f.Enable();
        f.Invoke("SetDesktopPetPosition", 300.0, 200.0, true);
        f.Measure(scale);
        Assert.AreEqual(scale, VisualTreeHelper.GetDpi(f.Pet).DpiScaleX);
        Assert.IsTrue(f.Hit(356, 275), "小猫身体可点击。");
        Assert.IsFalse(f.Hit(301, 201), "素材周围透明留白必须穿透。");
        Assert.IsNull(f.Pet.InputHitTest(new Point(1, 1)), "WPF 命中同样应穿透透明像素。");
        Assert.AreSame(f.Pet, f.Pet.InputHitTest(new Point(56, 75)));
        Assert.AreSame(f.Pet, f.Window.RootGrid.InputHitTest(new Point(356, 275)),
            "空的图标画布不能挡住猫的输入。");
        var icon = new Border { Width = 112, Height = 112, Background = Brushes.White };
        Canvas.SetLeft(icon, 300);
        Canvas.SetTop(icon, 200);
        f.Window.IconCanvas.Children.Add(icon);
        f.Measure(scale);
        Assert.AreSame(icon, f.Window.RootGrid.InputHitTest(new Point(356, 275)),
            "重叠时文件图标必须优先收到输入。");
        f.Window.IconCanvas.Children.Remove(icon);

        f.Invoke("SetDesktopPetPosition", 500.0, 250.0, true);
        f.Measure(scale);
        Assert.IsFalse(f.Hit(356, 275), "拖动后旧位置不得保留命中区域。");
        Assert.IsTrue(f.Hit(556, 325));
        f.Render($"cat-idle-{scale}.png", scale);
        for (int i = 0; i < 5; i++) f.Pet.AdvanceAnimation();
        Assert.AreEqual(2, f.Pet.CurrentFrame, "待机之后应进入打盹。");
        f.Render($"cat-sleep-{scale}.png", scale);
        f.Pet.ReactToTouch();
        Assert.AreEqual(4, f.Pet.CurrentFrame);
        f.Render($"cat-touch-{scale}.png", scale);
    }

    [STATestMethod]
    public void SystemTab_PickerEntryFitsAndApplyingSelectionCanReopenHiddenPet()
    {
        using var f = new Fixture();
        f.Window.ControlPanel.Visibility = Visibility.Visible;
        f.Window.ExpandedCommands.Visibility = Visibility.Visible;
        f.Window.ControlPanelTabs.SelectedItem = f.Window.SystemCommandTab;
        f.Measure(1.5);
        Assert.IsTrue(f.Window.DesktopPetToggle.IsVisible);
        Assert.IsTrue(f.Window.DesktopPetToggle.ActualHeight >= 30);
        Point bottom = f.Window.DesktopPetToggle.TranslatePoint(
            new Point(0, f.Window.DesktopPetToggle.ActualHeight), f.Window.ExpandedCommands);
        Assert.IsTrue(bottom.Y <= f.Window.ExpandedCommands.ActualHeight);
        Assert.AreEqual("选择桌宠", f.Window.DesktopPetToggle.Content);
        f.Invoke("ApplyDesktopPetSelection", "pixelpaws", true, false);
        Assert.IsTrue(f.Layout.DesktopPet.IsVisible);
        Assert.IsTrue(f.Pet.AnimationRunning);
        f.Invoke("SetDesktopPetPosition", 500.0, 250.0, true);
        f.Measure(1.5);
        f.Render("cat-system-toggle-1.5.png", 1.5);
    }

    [STATestMethod]
    [DataRow("pixelpaws")]
    [DataRow("vpet")]
    public void Animation_HiddenPausedSafeOrClosing_StopsWithoutSavingLayout(string character)
    {
        using var f = new Fixture();
        f.Enable(character);
        Assert.IsTrue(f.Pet.AnimationRunning);
        long generation = f.Field<long>("_layoutSaveGeneration");
        bool dirty = f.Field<bool>("_layoutDirty");
        for (int i = 0; i < 12; i++) f.Pet.AdvanceAnimation();
        Assert.AreEqual(generation, f.Field<long>("_layoutSaveGeneration"));
        Assert.AreEqual(dirty, f.Field<bool>("_layoutDirty"), "动画不应写布局。");

        foreach (string reason in new[] { "_organizerPaused", "_isSafeModeActive", "_isClosing" })
        {
            f.Set(reason, true);
            f.Invoke("UpdateDesktopPetVisibility");
            Assert.AreEqual(Visibility.Collapsed, f.Pet.Visibility);
            Assert.IsFalse(f.Pet.AnimationRunning);
            int frame = f.Pet.CurrentFrame;
            f.Pet.AdvanceAnimation();
            Assert.AreEqual(frame, f.Pet.CurrentFrame, "排队的 tick 在停止后不得推进。");
            Assert.IsTrue(f.Layout.DesktopPet.IsVisible, "临时暂停不能覆盖显示偏好。");
            f.Set(reason, false);
            f.Invoke("UpdateDesktopPetVisibility");
            Assert.IsTrue(f.Pet.AnimationRunning);
        }
        f.Invoke("SetDesktopPetVisible", false);
        Assert.IsFalse(f.Pet.AnimationRunning);
        Assert.IsFalse(f.Layout.DesktopPet.IsVisible);
        Assert.IsFalse(f.Window.DesktopPetToggle.IsChecked);
    }

    [STATestMethod]
    [DataRow("_organizerPaused", "继续整理")]
    [DataRow("_isSafeModeActive", "关闭安全模式")]
    public void EnableDuringTemporaryPause_PreservesPreferenceAndExplainsHiddenState(string reason, string expectedHint)
    {
        using var f = new Fixture();
        f.Set(reason, true);
        f.Invoke("SetDesktopPetVisible", true);
        Assert.IsTrue(f.Layout.DesktopPet.IsVisible);
        Assert.AreEqual(Visibility.Collapsed, f.Pet.Visibility);
        Assert.IsFalse(f.Pet.AnimationRunning);
        StringAssert.Contains(f.Window.StatusText.Text, expectedHint);
    }

    [STATestMethod]
    [DataRow("pixelpaws")]
    [DataRow("vpet")]
    public void Drag_CommitOnce_OrRestoreOnPauseAndCaptureLoss(string character)
    {
        using var f = new Fixture();
        f.Enable(character);
        f.BeginFakeDrag(new Point(200, 220), new Point(350, 330));
        Assert.IsTrue((bool)f.Invoke("IsUserInteractionActive")!);
        f.Invoke("CompleteDesktopPetDrag", true);
        Assert.AreEqual(350, f.Layout.DesktopPet.X);
        Assert.AreEqual(330, f.Layout.DesktopPet.Y);
        f.Invoke("CompleteDesktopPetDrag", false);
        Assert.AreEqual(350, f.Layout.DesktopPet.X, "松开后失捕获不能再次回滚或提交。");

        f.BeginFakeDrag(new Point(350, 330), new Point(600, 400));
        f.Set("_organizerPaused", true);
        f.Invoke("UpdateDesktopPetVisibility");
        Assert.IsFalse(f.Field<bool>("_isDesktopPetDragging"));
        Assert.AreEqual(new Point(350, 330), f.Invoke("GetDesktopPetPosition"));
        Assert.AreEqual(350, f.Layout.DesktopPet.X);
        Assert.IsFalse(f.Pet.AnimationRunning);

        f.Set("_organizerPaused", false);
        f.Invoke("UpdateDesktopPetVisibility");
        f.BeginFakeDrag(new Point(350, 330), new Point(600, 400));
        f.Invoke("ResetAllInteractionState", true);
        Assert.AreEqual(new Point(350, 330), f.Invoke("GetDesktopPetPosition"));
        Assert.IsFalse(f.Field<bool>("_isDesktopPetDragging"));
    }

    [STATestMethod]
    [DataRow("pixelpaws")]
    [DataRow("vpet")]
    public void MonitorRemoval_ClampsPet_ButWorkspaceRemapDoesNotMoveIt(string character)
    {
        using var f = new Fixture();
        f.Enable(character);
        f.Invoke("SetDesktopPetPosition", 500.0, 250.0, true);
        WorkspaceLayoutState snapshot = WorkspaceLayoutManager.Capture(f.Layout);
        f.Layout.DesktopPet.IsVisible = false;
        f.Layout.DesktopPet.X = 700;
        WorkspaceLayoutManager.Apply(f.Layout, snapshot);
        Assert.AreEqual(700, f.Layout.DesktopPet.X);
        Assert.IsFalse(f.Layout.DesktopPet.IsVisible, "工作区不应重新打开全局配件。");
        Assert.AreEqual(character, f.Layout.DesktopPet.CharacterId);
        DesktopGeometry dual = new([
            Monitor("PRIMARY", new Rect(0, 0, 1000, 700), true),
            Monitor("SECONDARY", new Rect(1000, 0, 800, 700), false)]);
        f.Invoke("RemapLayoutBetweenGeometries", dual, f.Geometry);
        Assert.AreEqual(700, f.Layout.DesktopPet.X, "工作区拓扑迁移不应挪动全局配件。");
        f.Layout.DesktopPet.X = 1600;
        f.Layout.DesktopPet.Y = 620;
        Assert.IsTrue((bool)f.Invoke("RemapDesktopPet", dual, f.Geometry)!);
        f.Invoke("ApplyDesktopPetPosition");
        Assert.IsTrue(f.Layout.DesktopPet.X >= 0 && f.Layout.DesktopPet.X <= 1000 - f.Pet.Width);
        Assert.IsTrue(f.Layout.DesktopPet.Y >= 0 && f.Layout.DesktopPet.Y <= 700 - f.Pet.Height);
    }

    [STATestMethod]
    public void PetAndSettingsMenus_ShareFluentStyleAndRefreshTheirOwnCharacterAndActionItems()
    {
        using var f = new Fixture();
        f.Enable("vpet");
        var petMenu = f.Pet.ContextMenu;
        var settingsMenu = f.Window.DesktopPetToggle.ContextMenu;
        var reference = f.Window.RecycleBinWidget.ContextMenu;
        var theme = reference.Resources.MergedDictionaries.Single(dictionary =>
            dictionary.Source?.OriginalString.Contains("PresentationFramework.Fluent;", StringComparison.Ordinal) == true);

        Assert.AreNotSame(petMenu, settingsMenu);
        foreach (var menu in new[] { petMenu, settingsMenu })
        {
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            Assert.IsTrue(menu.Resources.MergedDictionaries.Contains(theme));
            Assert.IsNotNull(menu.Style);
            Assert.AreSame(reference.Style, menu.Style);
            var characters = CharacterChoices(menu).ToArray();
            Assert.HasCount(6, characters);
            Assert.AreEqual("vpet", characters.Single(item => item.IsChecked).Tag);
            Assert.IsTrue(characters.All(item => item.IsCheckable && item.Icon is null));
            Assert.HasCount(2, menu.Items.OfType<Separator>().ToArray());
            foreach (var command in menu.Items.OfType<MenuItem>())
            {
                Assert.IsFalse(command.IsCheckable);
                Assert.IsInstanceOfType<TextBlock>(command.Icon, command.Header.ToString());
            }
            foreach (var action in SubmenuCommands(menu, "互动动作"))
                Assert.IsInstanceOfType<TextBlock>(action.Icon, action.Header.ToString());
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        }

        f.Invoke("SetDesktopPetCharacter", DesktopPetCatalog.SunsetDuoId);
        settingsMenu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.AreEqual(DesktopPetCatalog.SunsetDuoId, CharacterChoices(settingsMenu).Single(i => i.IsChecked).Tag);
        Assert.IsTrue(SceneChoice(settingsMenu).IsChecked);
        var duoActions = SubmenuCommands(settingsMenu, "互动动作").Where(i => Equals(i.Tag, "duo-action")).ToArray();
        Assert.HasCount(2, duoActions);
        Assert.IsTrue(duoActions.All(i => i.Visibility == Visibility.Visible && i.IsEnabled));
        Assert.AreEqual("vpet", CharacterChoices(petMenu).Single(i => i.IsChecked).Tag);
        settingsMenu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));

        f.Set("_isDesktopPetDragging", true);
        petMenu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.AreEqual(DesktopPetCatalog.SunsetDuoId, CharacterChoices(petMenu).Single(i => i.IsChecked).Tag);
        Assert.IsTrue(SubmenuCommands(petMenu, "互动动作").All(i => !i.IsEnabled));
        petMenu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        f.Set("_isDesktopPetDragging", false);
    }

    [STATestMethod]
    public void CharacterMenu_PreservesHiddenChoice_AndCancelsDragBeforeChangingSize()
    {
        using var f = new Fixture();
        ContextMenu menu = f.Window.DesktopPetToggle.ContextMenu;
        Assert.AreNotSame(menu, f.Pet.ContextMenu, "两个入口不能争用同一个菜单实例。");
        MenuItem vpet = CharacterChoices(menu).Single(item => Equals(item.Tag, "vpet"));
        vpet.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        f.Measure(1);
        Assert.AreEqual("vpet", f.Layout.DesktopPet.CharacterId);
        Assert.AreEqual("vpet", f.Pet.CharacterId);
        Assert.AreEqual(168, f.Pet.Width);
        Assert.AreEqual(Visibility.Collapsed, f.Pet.Visibility);
        Assert.IsFalse(f.Layout.DesktopPet.IsVisible);
        Assert.IsFalse(f.Pet.AnimationRunning);
        AppLayoutData saved = LayoutJsonSerializer.Deserialize(JsonSerializer.Serialize(f.Layout)).Layout;
        Assert.AreEqual("vpet", saved.DesktopPet.CharacterId);
        Assert.IsFalse(saved.DesktopPet.IsVisible);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.IsTrue(vpet.IsChecked);
        var actions = SubmenuCommands(menu, "互动动作").Where(item => Equals(item.Tag, "action")).ToArray();
        Assert.HasCount(4, actions);
        Assert.IsTrue(actions.All(item => !item.IsEnabled));

        f.Enable("vpet");
        Assert.AreEqual(168, f.Pet.ActualWidth);
        f.BeginFakeDrag(new Point(300, 200), new Point(650, 400));
        f.Invoke("SetDesktopPetCharacter", "pixelpaws");
        Assert.IsFalse(f.Field<bool>("_isDesktopPetDragging"));
        Assert.AreEqual(new Point(300, 200), f.Invoke("GetDesktopPetPosition"));
        Assert.AreEqual(300, f.Layout.DesktopPet.X);
        Assert.AreEqual("idle", f.Pet.CurrentClip);
        f.Invoke("SetDesktopPetPosition", 888.0, 588.0, true);
        f.Invoke("SetDesktopPetCharacter", "vpet");
        Assert.AreEqual(new Point(832, 532), f.Invoke("GetDesktopPetPosition"), "更大角色须重新夹入工作区。");
    }

    [STATestMethod]
    [DataRow("pixelpaws")]
    [DataRow("black-haired")]
    [DataRow("sunset-duo")]
    public void ReplyNodKeepsTheFeetPlantedAndYieldsToDragOrRest(string character)
    {
        using var f = new Fixture(); f.Enable(character);
        var pet = f.Pet;
        pet.Reply(animate: false);
        pet.AdvanceAnimation();
        Assert.IsTrue(pet.CharacterMotionTransform.IsIdentity);
        pet.Reply(animate: true);
        pet.AdvanceAnimation();
        var nod = pet.CharacterMotionTransform;
        Assert.IsTrue(nod.M22 < 1);
        var bounds = pet.CharacterBounds;
        var foot = new Point(bounds.X + bounds.Width / 2, bounds.Bottom);
        Assert.AreEqual(foot.Y, nod.Transform(foot).Y, .001);
        var frame = pet.CurrentFrame;
        pet.Reply(animate: true);
        Assert.AreEqual(nod, pet.CharacterMotionTransform, "连续回复应延续同一次点头。");
        for (int i = 0; i < 12 && !pet.CharacterMotionTransform.IsIdentity; i++) pet.AdvanceAnimation();
        Assert.IsTrue(pet.CharacterMotionTransform.IsIdentity);
        Assert.AreEqual(frame, pet.CurrentFrame, "点头结束后应接着原姿势播放。");
        pet.Reply(animate: true); pet.AdvanceAnimation(); pet.Rest();
        Assert.IsTrue(pet.CharacterMotionTransform.IsIdentity);
        AdvanceUntil(pet, "sleepLoop");
        pet.Reply(animate: true); pet.AdvanceAnimation();
        Assert.IsTrue(pet.CharacterMotionTransform.M22 < 1);
        pet.SetDragging(true); pet.Reply(animate: true);
        Assert.IsTrue(pet.CharacterMotionTransform.IsIdentity, "提起时不能叠加点头。");
    }

    [STATestMethod]
    public void CatGreetingUsesASlowBlinkAndHeartsWithoutThePettingHand()
    {
        using var f = new Fixture(); f.Enable();
        f.Pet.Wave();
        var frames = new List<int>();
        while (f.Pet.CurrentClip == "wave" && frames.Count < 15)
        {
            frames.Add(f.Pet.CurrentFrame);
            f.Pet.Wave();
            f.Pet.AdvanceAnimation();
        }
        Assert.AreEqual("idle", f.Pet.CurrentClip);
        Assert.AreEqual(0, frames[0]);
        Assert.Contains(1, frames);
        Assert.Contains(5, frames);
        Assert.DoesNotContain(4, frames, "招呼时不应出现摸头的手。");
        f.Pet.ReactToTouch();
        Assert.AreEqual(4, f.Pet.CurrentFrame);
    }

    [STATestMethod]
    public void VPetActions_CompleteTransitions_ReuseTimerAndCache_WithoutSaving()
    {
        using var f = new Fixture();
        f.Enable("vpet");
        var timer = (DispatcherTimer)typeof(DesktopPetWidget).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Pet)!;
        long generation = f.Field<long>("_layoutSaveGeneration");
        bool dirty = f.Field<bool>("_layoutDirty");
        AdvanceUntil(f.Pet, "sleepStart", 200);
        AdvanceUntil(f.Pet, "sleepLoop");
        for (int i = 0; i < 18; i++) f.Pet.AdvanceAnimation();
        Assert.AreEqual("sleepLoop", f.Pet.CurrentClip);
        f.Pet.ReactToTouch();
        Assert.AreEqual("sleepEnd", f.Pet.CurrentClip, "睡眠中触摸应先唤醒。");
        AdvanceUntil(f.Pet, "touchStart");
        AdvanceUntil(f.Pet, "touchLoop");
        AdvanceUntil(f.Pet, "touchEnd");
        AdvanceUntil(f.Pet, "idle");
        for (int iteration = 0; iteration < 100; iteration++)
        {
            f.Pet.SetDragging(true);
            Assert.AreEqual("raisedStart", f.Pet.CurrentClip);
            Assert.IsTrue(f.Pet.AnimationRunning, "可见时提起动画应继续播放。");
            AdvanceUntil(f.Pet, "raisedLoop");
            for (int i = 0; i < 15; i++) f.Pet.AdvanceAnimation();
            Assert.AreEqual("raisedLoop", f.Pet.CurrentClip);
            f.Pet.SetDragging(false);
            Assert.AreEqual("fall", f.Pet.CurrentClip);
            AdvanceUntil(f.Pet, "raisedEnd");
            AdvanceUntil(f.Pet, "idle");
            f.Pet.Rest();
            AdvanceUntil(f.Pet, "sleepLoop");
            f.Pet.WakeUp();
            AdvanceUntil(f.Pet, "idle");
            f.Pet.SetCharacter("pixelpaws");
            f.Pet.SetCharacter("vpet");
        }
        Assert.AreSame(timer, typeof(DesktopPetWidget).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Pet));
        Assert.AreEqual(generation, f.Field<long>("_layoutSaveGeneration"));
        Assert.AreEqual(dirty, f.Field<bool>("_layoutDirty"));
        foreach (string clip in VPetAnimation.ClipNames) Assert.AreSame(VPetAnimation.GetClip(clip), VPetAnimation.GetClip(clip));
        f.Pet.Rest();
        f.Invoke("SetDesktopPetVisible", false);
        Assert.IsFalse(timer.IsEnabled);
        f.Pet.AdvanceAnimation();
        Assert.AreEqual("idle", f.Pet.CurrentClip);
    }

    [STATestMethod]
    [DataRow("pixelpaws")]
    [DataRow("vpet")]
    [DataRow("black-haired")]
    [DataRow("pink-haired")]
    [DataRow("sunset-duo")]
    public void RepeatedPetActions_PreserveProgressAndStillFinish(string character)
    {
        using var f = new Fixture(); f.Enable(character);
        f.Pet.ReactToTouch();
        if (character != "pixelpaws") AdvanceUntil(f.Pet, "touchLoop");
        f.Pet.AdvanceAnimation();
        string clip = f.Pet.CurrentClip;
        int frame = f.Pet.CurrentFrame;
        f.Pet.ReactToTouch();
        Assert.AreEqual(clip, f.Pet.CurrentClip);
        Assert.AreEqual(frame, f.Pet.CurrentFrame, "连续摸头不能把正在播放的动作拉回起点。");
        for (int i = 0; i < 100 && f.Pet.CurrentClip != "idle"; i++)
        { f.Pet.ReactToTouch(); f.Pet.AdvanceAnimation(); }
        Assert.AreEqual("idle", f.Pet.CurrentClip, "持续点击也应允许当前动作自然收尾。");

        f.Pet.Rest(); AdvanceUntil(f.Pet, "sleepLoop"); f.Pet.AdvanceAnimation();
        frame = f.Pet.CurrentFrame;
        f.Pet.Rest();
        Assert.AreEqual("sleepLoop", f.Pet.CurrentClip);
        Assert.AreEqual(frame, f.Pet.CurrentFrame, "已经休息时不能再次播放入睡动作。");
        f.Pet.WakeUp(); AdvanceUntil(f.Pet, "idle"); f.Pet.AdvanceAnimation();
        frame = f.Pet.CurrentFrame;
        f.Pet.WakeUp();
        Assert.AreEqual(frame, f.Pet.CurrentFrame, "清醒时的唤醒请求不应打断待机。");
    }

    [STATestMethod]
    [DataRow("vpet")]
    [DataRow("black-haired")]
    [DataRow("pink-haired")]
    [DataRow("sunset-duo")]
    public void PetWake_ContinuesFromCurrentFrameAndUsesLatestRequest(string character)
    {
        using var f = new Fixture(); f.Enable(character);
        f.Pet.Rest(); AdvanceUntil(f.Pet, "sleepLoop");
        f.Pet.ReactToTouch(); f.Pet.AdvanceAnimation();
        int frame = f.Pet.CurrentFrame;
        f.Pet.ReactToTouch();
        Assert.AreEqual("sleepEnd", f.Pet.CurrentClip);
        Assert.AreEqual(frame, f.Pet.CurrentFrame, "唤醒中再次触摸只能更新后续动作，不能重播唤醒。");
        f.Pet.WakeUp();
        Assert.AreEqual(frame, f.Pet.CurrentFrame);
        if (character == "sunset-duo") f.Pet.LookAtPartner(); else f.Pet.Wave();
        Assert.AreEqual(frame, f.Pet.CurrentFrame);
        string expected = character == "sunset-duo" ? "look" : character == "vpet" ? "touchStart" : "wave";
        AdvanceUntil(f.Pet, expected); AdvanceUntil(f.Pet, "idle");
        f.Pet.Rest(); AdvanceUntil(f.Pet, "sleepLoop");
        f.Pet.ReactToTouch(); f.Pet.AdvanceAnimation();
        f.Pet.WakeUp(); AdvanceUntil(f.Pet, "idle");
        Assert.AreEqual("idle", f.Pet.CurrentClip, "最后一次唤醒应取消先前预约的互动。");
    }

    [STATestMethod]
    public void PetActionSwitch_FinishesTouchEndingAndKeepsOnlyLatestRequest()
    {
        using var f = new Fixture(); f.Enable(DesktopPetCatalog.SunsetDuoId);
        f.Pet.ReactToTouch(); AdvanceUntil(f.Pet, "touchLoop");
        int frame = f.Pet.CurrentFrame;
        f.Pet.Wave(); f.Pet.LookAtPartner(); f.Pet.SwayHands();
        Assert.AreEqual("touchLoop", f.Pet.CurrentClip);
        Assert.AreEqual(frame, f.Pet.CurrentFrame, "不同动作应等当前动作收尾，避免姿势突然切换。");
        AdvanceUntil(f.Pet, "touchEnd");
        AdvanceUntil(f.Pet, "sway"); f.Pet.AdvanceAnimation();
        frame = f.Pet.CurrentFrame;
        f.Pet.SwayHands();
        Assert.AreEqual(frame, f.Pet.CurrentFrame);
        AdvanceUntil(f.Pet, "idle");
        f.Pet.AdvanceAnimation();
        Assert.AreEqual("idle", f.Pet.CurrentClip, "不能积压并继续执行已被替代的挥手、相视请求。");

        f.Pet.Wave(); f.Pet.AdvanceAnimation();
        f.Pet.Rest();
        Assert.AreEqual("wave", f.Pet.CurrentClip);
        AdvanceUntil(f.Pet, "sleepStart"); AdvanceUntil(f.Pet, "sleepLoop");
    }

    [STATestMethod]
    [DataRow("drag")]
    [DataRow("hide")]
    [DataRow("character")]
    public void PetPendingAction_IsDiscardedWhenInteractionContextChanges(string change)
    {
        using var f = new Fixture(); f.Enable("black-haired");
        f.Pet.ReactToTouch(); AdvanceUntil(f.Pet, "touchLoop");
        f.Pet.Rest();
        Assert.AreEqual("touchLoop", f.Pet.CurrentClip);
        if (change == "drag")
        {
            f.Pet.SetDragging(true);
            Assert.AreEqual("raisedStart", f.Pet.CurrentClip, "拖动始终立即响应。");
            f.Pet.SetDragging(false);
        }
        else if (change == "hide") { f.Pet.SetActive(false); f.Pet.SetActive(true); }
        else { f.Pet.SetCharacter("vpet"); f.Pet.SetCharacter("black-haired"); }
        AdvanceUntil(f.Pet, "idle");
        for (int i = 0; i < 10; i++)
        { f.Pet.AdvanceAnimation(); Assert.AreEqual("idle", f.Pet.CurrentClip); }
    }

    [STATestMethod]
    public void PetActionSwitch_RepeatingCurrentActionOrWakingCancelsAnOlderRequest()
    {
        using var f = new Fixture(); f.Enable(DesktopPetCatalog.SunsetDuoId);
        f.Pet.Wave(); f.Pet.AdvanceAnimation();
        int frame = f.Pet.CurrentFrame;
        f.Pet.LookAtPartner(); f.Pet.Wave();
        Assert.AreEqual("wave", f.Pet.CurrentClip);
        Assert.AreEqual(frame, f.Pet.CurrentFrame);
        for (int i = 0; i < 30 && f.Pet.CurrentClip != "idle"; i++)
        { Assert.AreEqual("wave", f.Pet.CurrentClip); f.Pet.AdvanceAnimation(); }
        Assert.AreEqual("idle", f.Pet.CurrentClip);

        f.Pet.ReactToTouch(); f.Pet.Rest(); f.Pet.WakeUp();
        for (int i = 0; i < 30 && f.Pet.CurrentClip != "idle"; i++)
        { Assert.IsFalse(f.Pet.CurrentClip.StartsWith("sleep", StringComparison.Ordinal)); f.Pet.AdvanceAnimation(); }
        Assert.AreEqual("idle", f.Pet.CurrentClip);
    }

    [STATestMethod]
    [DataRow("black-haired")]
    [DataRow("sunset-duo")]
    public void PetActionSwitch_RenderedPoseRemainsStableWhileNextActionWaits(string character)
    {
        using var f = new Fixture(); f.Enable(character);
        f.Invoke("SetDesktopPetPosition", 300.0, 200.0, true); f.Measure(1);
        bool export = Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_MOTION_QA") == "1";
        var preview = new List<(BitmapSource Image, int Milliseconds)>();
        var timer = (DispatcherTimer)typeof(DesktopPetWidget).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Pet)!;
        BitmapSource Capture()
        {
            f.Window.RootGrid.UpdateLayout();
            int size = (int)f.Pet.Width;
            var image = new RenderTargetBitmap(1000, 700, 96, 96, PixelFormats.Pbgra32);
            Brush background = f.Window.RootGrid.Background;
            try { f.Window.RootGrid.Background = null; f.Window.RootGrid.UpdateLayout(); image.Render(f.Window.RootGrid); }
            finally { f.Window.RootGrid.Background = background; }
            return new CroppedBitmap(image, new Int32Rect(300, 200, size, size));
        }
        void PlayUntil(string target)
        {
            for (int i = 0; i < 100 && f.Pet.CurrentClip != target; i++)
            {
                if (export) preview.Add((Capture(), (int)timer.Interval.TotalMilliseconds));
                f.Pet.AdvanceAnimation();
            }
            Assert.AreEqual(target, f.Pet.CurrentClip);
        }
        f.Pet.ReactToTouch(); PlayUntil("touchLoop");
        byte[] touching = BgraPixels(Capture());
        Assert.AreEqual(0, touching[3], "实际控件预览的角落应透明，不能带入测试窗口底色。");
        f.Pet.Wave();
        CollectionAssert.AreEqual(touching, BgraPixels(Capture()), "排队切换不得提前更换正在绘制的姿势。");
        PlayUntil("wave");
        if (export) preview.Add((Capture(), (int)timer.Interval.TotalMilliseconds));
        f.Pet.AdvanceAnimation();
        byte[] waving = BgraPixels(Capture());
        Assert.IsFalse(touching.SequenceEqual(waving), "必须绘制真实动作，不能让空白图像通过稳定性检查。");
        f.Pet.Wave(); f.Pet.Rest();
        CollectionAssert.AreEqual(waving, BgraPixels(Capture()));
        PlayUntil("sleepLoop");
        if (export) preview.Add((Capture(), 800));
        f.Pet.WakeUp();
        if (export) preview.Add((Capture(), (int)timer.Interval.TotalMilliseconds));
        f.Pet.AdvanceAnimation();
        byte[] waking = BgraPixels(Capture());
        f.Pet.ReactToTouch(); f.Pet.WakeUp();
        CollectionAssert.AreEqual(waking, BgraPixels(Capture()), "重复唤醒也必须保持实际控件的当前姿势。");
        PlayUntil("idle");
        if (export)
        {
            preview.Add((Capture(), 1000));
            SaveFallPreview(preview, character + "-transitions", "artifacts/pet-motion-qa");
        }
    }

    [STATestMethod]
    public void SunsetDuo_ManualInteractionRestartsQuietIntervalWithoutResettingAmbientOrder()
    {
        using var f = new Fixture(); f.Enable(DesktopPetCatalog.SunsetDuoId);
        AdvanceUntil(f.Pet, "wave"); AdvanceUntil(f.Pet, "idle");
        int idleFrames = VPetAnimation.GetClip(DesktopPetCatalog.SunsetDuoId, "idle").Frames.Length;
        for (int i = 0; i < 2 * idleFrames; i++) f.Pet.AdvanceAnimation();
        f.Pet.ReactToTouch(); AdvanceUntil(f.Pet, "idle");
        for (int i = 0; i < 3 * idleFrames - 1; i++)
        { f.Pet.AdvanceAnimation(); Assert.AreEqual("idle", f.Pet.CurrentClip, "互动之后应保留完整的安静待机间隔。"); }
        f.Pet.AdvanceAnimation();
        Assert.AreEqual("look", f.Pet.CurrentClip, "显式互动不应让自动动作总从挥手重新轮换。");
    }

    [STATestMethod]
    public void SunsetDuo_ManualRestKeepsAutomaticSleepPoseAndPreventsAutomaticWake()
    {
        using var f = new Fixture(); f.Enable(DesktopPetCatalog.SunsetDuoId);
        AdvanceUntil(f.Pet, "sleepLoop", 200); f.Pet.AdvanceAnimation();
        int frame = f.Pet.CurrentFrame;
        f.Pet.Rest();
        Assert.AreEqual("sleepLoop", f.Pet.CurrentClip);
        Assert.AreEqual(frame, f.Pet.CurrentFrame);
        for (int i = 0; i < 30; i++) f.Pet.AdvanceAnimation();
        Assert.AreEqual("sleepLoop", f.Pet.CurrentClip, "手动休息应延续自动休息的姿势，并持续到用户唤醒。");
    }

    [STATestMethod]
    public void VPetLanding_PlaysImpactThenRecovery_WithAQuickerUnevenRhythm()
    {
        using var f = new Fixture();
        f.Enable("vpet");
        f.Pet.SetDragging(true);
        f.Pet.SetDragging(false);
        AdvanceUntil(f.Pet, "raisedEnd");
        VPetAnimation.Clip landing = VPetAnimation.GetClip("raisedEnd");
        var timer = (DispatcherTimer)typeof(DesktopPetWidget)
            .GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Pet)!;

        // 保留接触、缓冲、撑起和站稳姿势，跳过重复趴地与末尾大幅摇摆。
        int[] expectedCells = [0, 4, 6, 8, 1, 3, 7, 11, 13, 14, 15, 18, 19, 20];
        int[] expectedDurations = [45, 45, 65, 160, 70, 80, 85, 85, 95, 85, 80, 85, 110, 150];
        Assert.HasCount(expectedCells.Length, landing.Frames);
        Assert.HasCount(expectedCells.Length, landing.Milliseconds);
        Assert.AreEqual(1240, landing.Milliseconds.Sum());
        using Stream stream = VPetAnimation.OpenResource("Assets/Pets/VPet/RaisedEnd.png");
        var sheet = new BitmapImage();
        sheet.BeginInit();
        sheet.CacheOption = BitmapCacheOption.OnLoad;
        sheet.StreamSource = stream;
        sheet.EndInit();
        sheet.Freeze();

        for (int step = 0; step < expectedCells.Length; step++)
        {
            Assert.AreEqual("raisedEnd", f.Pet.CurrentClip);
            Assert.AreEqual(step, f.Pet.CurrentFrame);
            int cell = expectedCells[step];
            var expected = new CroppedBitmap(sheet, new Int32Rect(cell % 8 * 192, cell / 8 * 192, 192, 192));
            byte[] expectedPixels = BgraPixels(expected);
            VPetAnimation.Frame current = landing.Frames[f.Pet.CurrentFrame];
            CollectionAssert.AreEqual(expectedPixels, BgraPixels(current.Image),
                $"落地第 {step} 帧应使用原图集第 {cell} 格，不能交错回退到前一段姿势。");
            byte[] expectedAlpha = Enumerable.Range(0, 192 * 192)
                .Select(pixel => expectedPixels[pixel * 4 + 3]).ToArray();
            CollectionAssert.AreEqual(expectedAlpha, current.Alpha,
                "透明命中缓存也必须跟随实际播放图像。");

            int expectedMilliseconds = expectedDurations[step];
            Assert.AreEqual(expectedMilliseconds, landing.Milliseconds[step],
                "落地缓冲须稍停，起身须连续，不能恢复均匀慢放或重复趴地。");
            Assert.AreEqual(TimeSpan.FromMilliseconds(expectedMilliseconds), timer.Interval);
            f.Pet.AdvanceAnimation();
        }
        Assert.AreEqual("idle", f.Pet.CurrentClip, "完整恢复站立后才回到待机。");
    }

    [STATestMethod]
    [DataRow(false, 1.0)]
    [DataRow(true, 1.5)]
    [DataRow(true, 2.0)]
    public void VPetFall_KeepsTheReleasePose_Accelerates_AndMovesHitGeometryWithTheImage(bool scene, double scale)
    {
        using var f = new Fixture();
        f.Enable("vpet");
        f.Invoke("SetDesktopPetScene", scene);
        f.Invoke("SetDesktopPetPosition", 300.0, 200.0, true);
        f.Measure(scale);
        f.Pet.SetDragging(true);
        AdvanceUntil(f.Pet, "raisedLoop");
        f.Pet.AdvanceAnimation();
        VPetAnimation.Frame releasedFrame = f.Pet.CurrentVPetFrame;
        var preview = new List<(BitmapSource Image, int Milliseconds)>();
        void Capture(int milliseconds)
        {
            if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_FALL_QA") != "1") return;
            f.Window.RootGrid.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)(1000 * scale),
                (int)(700 * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            Brush originalBackground = f.Window.RootGrid.Background;
            f.Window.RootGrid.Background = null;
            try { bitmap.Render(f.Window.RootGrid); }
            finally { f.Window.RootGrid.Background = originalBackground; }
            var crop = new CroppedBitmap(bitmap, new Int32Rect((int)(f.Pet.Margin.Left * scale),
                (int)(f.Pet.Margin.Top * scale), (int)(f.Pet.ActualWidth * scale), (int)(f.Pet.ActualHeight * scale)));
            Assert.IsTrue(BgraPixels(crop).Where((value, index) => index % 4 == 3).Any(alpha => alpha > 32),
                "动作预览必须包含实际控件画面，不能导出空白图。");
            crop.Freeze();
            preview.Add((crop, milliseconds));
        }
        Capture(200);
        long saveGeneration = f.Field<long>("_layoutSaveGeneration");
        Thickness originalPosition = f.Pet.Margin;
        f.Pet.SetDragging(false);
        Assert.AreEqual("fall", f.Pet.CurrentClip);
        Assert.AreSame(releasedFrame, f.Pet.CurrentVPetFrame, "松手不能立刻换成趴地图像。");
        Assert.IsTrue(f.Pet.CharacterMotionTransform.IsIdentity);
        var timer = (DispatcherTimer)typeof(DesktopPetWidget)
            .GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Pet)!;
        Rect bounds = f.Pet.CharacterBounds;
        double lastY = 0, lastVelocity = 0;
        int fallDuration = 0;
        for (int step = 0; step < 6; step++)
        {
            Assert.AreEqual("fall", f.Pet.CurrentClip);
            Assert.AreSame(releasedFrame, f.Pet.CurrentVPetFrame, "下落复用冻结帧，不逐帧生成位图。");
            Matrix motion = f.Pet.CharacterMotionTransform;
            Point pivot = new(bounds.X + bounds.Width * .5, bounds.Y + bounds.Height * .6);
            double y = motion.Transform(pivot).Y - pivot.Y;
            if (step > 0)
            {
                Assert.IsTrue(y > lastY);
                Assert.IsTrue(y - lastY > lastVelocity, "下落位移应逐步增大。");
                lastVelocity = y - lastY;
            }
            lastY = y;
            fallDuration += (int)timer.Interval.TotalMilliseconds;
            Capture((int)timer.Interval.TotalMilliseconds);
            Matrix inverse = motion;
            inverse.Invert();
            for (int py = 2; py < f.Pet.ActualHeight; py += 5)
            for (int px = 2; px < f.Pet.ActualWidth; px += 5)
            {
                Point sample = new(px, py);
                Point local = inverse.Transform(sample);
                bool inside = local.X >= bounds.Left && local.X < bounds.Right &&
                    local.Y >= bounds.Top && local.Y < bounds.Bottom;
                bool expected = inside && releasedFrame.Alpha[(int)((local.Y - bounds.Y) * 192 / bounds.Height) * 192 +
                    (int)((local.X - bounds.X) * 192 / bounds.Width)] > 32;
                Assert.AreEqual(expected, f.Pet.ContainsCharacterPoint(sample), "透明命中应随旋转和下落移动。");
            }
            Assert.AreEqual(originalPosition, f.Pet.Margin, "下落只改变角色画面，不能移动整棵树或写回布局。");
            f.Pet.AdvanceAnimation();
        }
        Assert.AreEqual(152, fallDuration);
        Assert.AreEqual("raisedEnd", f.Pet.CurrentClip);
        Assert.IsTrue(f.Pet.CharacterMotionTransform.IsIdentity);
        for (int remaining = 0; remaining < 20 && f.Pet.CurrentClip != "idle"; remaining++)
        {
            Capture((int)timer.Interval.TotalMilliseconds);
            f.Pet.AdvanceAnimation();
        }
        Assert.AreEqual("idle", f.Pet.CurrentClip);
        Capture(650);
        if (preview.Count > 0) SaveFallPreview(preview, $"fall-{(scene ? "scene" : "standalone")}-{scale}");
        Assert.AreEqual(saveGeneration, f.Field<long>("_layoutSaveGeneration"));
    }

    [STATestMethod]
    public void VPetFall_CanBeInterruptedWithoutLeavingAMotionOffsetOrTimer()
    {
        using var f = new Fixture();
        f.Enable("vpet");
        void Fall()
        {
            f.Pet.SetDragging(true);
            f.Pet.SetDragging(false);
            f.Pet.AdvanceAnimation();
            Assert.IsFalse(f.Pet.CharacterMotionTransform.IsIdentity);
        }
        Fall();
        f.Pet.SetDragging(true);
        Assert.AreEqual("raisedStart", f.Pet.CurrentClip);
        Assert.IsTrue(f.Pet.CharacterMotionTransform.IsIdentity);
        f.Pet.SetDragging(false);
        f.Pet.ReactToTouch();
        Assert.AreEqual("touchStart", f.Pet.CurrentClip);
        Assert.IsTrue(f.Pet.CharacterMotionTransform.IsIdentity);
        Fall();
        f.Pet.SetCharacter("pixelpaws");
        Assert.IsTrue(f.Pet.CharacterMotionTransform.IsIdentity);
        f.Pet.SetCharacter("vpet");
        Fall();
        f.Pet.SetActive(false);
        Assert.AreEqual("idle", f.Pet.CurrentClip);
        Assert.IsFalse(f.Pet.AnimationRunning);
        Assert.IsTrue(f.Pet.CharacterMotionTransform.IsIdentity);
    }

    [STATestMethod]
    public void VPetIdleBlink_PreservesOriginalFramesAndHitGeometry_AndChangesOnlyTheEyes()
    {
        using var f = new Fixture();
        f.Enable("vpet");
        VPetAnimation.Clip idle = VPetAnimation.GetClip("idle");
        var timer = (DispatcherTimer)typeof(DesktopPetWidget)
            .GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Pet)!;
        Assert.HasCount(10, idle.Frames);
        Assert.HasCount(10, idle.Milliseconds);
        Assert.AreEqual(3000, idle.Milliseconds.Sum());
        using Stream stream = VPetAnimation.OpenResource("Assets/Pets/VPet/Idle.png");
        var originalSheet = new BitmapImage();
        originalSheet.BeginInit();
        originalSheet.CacheOption = BitmapCacheOption.OnLoad;
        originalSheet.StreamSource = stream;
        originalSheet.EndInit();
        originalSheet.Freeze();

        for (int step = 0; step < 8; step++)
        {
            Assert.AreEqual("idle", f.Pet.CurrentClip);
            Assert.AreEqual(step, f.Pet.CurrentFrame);
            var original = new CroppedBitmap(originalSheet, new Int32Rect(step * 192, 0, 192, 192));
            CollectionAssert.AreEqual(BgraPixels(original), BgraPixels(idle.Frames[step].Image),
                $"待机原第 {step} 帧的像素必须完整保留。");
            f.Pet.AdvanceAnimation();
        }

        Assert.AreEqual(8, f.Pet.CurrentFrame);
        Assert.AreEqual(110, idle.Milliseconds[8]);
        Assert.AreEqual(TimeSpan.FromMilliseconds(110), timer.Interval);
        byte[] originalPixels = BgraPixels(new CroppedBitmap(originalSheet, new Int32Rect(0, 0, 192, 192)));
        VPetAnimation.Frame closedEyes = idle.Frames[8];
        byte[] closedPixels = BgraPixels(closedEyes.Image);
        byte[] originalAlpha = Enumerable.Range(0, 192 * 192)
            .Select(pixel => originalPixels[pixel * 4 + 3]).ToArray();
        CollectionAssert.AreEqual(originalAlpha, closedEyes.Alpha,
            "生成闭眼帧不能改变原人物的透明命中边界。");

        Int32Rect[] eyeRegions = [new(77, 49, 15, 15), new(99, 46, 13, 16)];
        int changedPixels = 0;
        for (int pixel = 0; pixel < 192 * 192; pixel++)
        {
            int offset = pixel * 4;
            if (originalPixels.AsSpan(offset, 4).SequenceEqual(closedPixels.AsSpan(offset, 4)))
                continue;
            changedPixels++;
            int x = pixel % 192;
            int y = pixel / 192;
            Assert.IsTrue(eyeRegions.Any(region => x >= region.X && x < region.X + region.Width &&
                y >= region.Y && y < region.Y + region.Height),
                $"闭眼修改不能影响眼部范围外的像素 ({x}, {y})。");
        }
        Assert.IsTrue(changedPixels > 0, "闭眼帧必须包含实际变化，不能重复原睁眼图片。");

        f.Pet.AdvanceAnimation();
        Assert.AreEqual("idle", f.Pet.CurrentClip);
        Assert.AreEqual(9, f.Pet.CurrentFrame);
        CollectionAssert.AreEqual(originalPixels, BgraPixels(idle.Frames[9].Image),
            "眨眼后必须恢复原第零帧，避免人物身体或画布跳动。");
        Assert.AreEqual(1390, idle.Milliseconds[9]);
        Assert.AreEqual(TimeSpan.FromMilliseconds(1390), timer.Interval);
        f.Pet.AdvanceAnimation();
        Assert.AreEqual("idle", f.Pet.CurrentClip);
        Assert.AreEqual(0, f.Pet.CurrentFrame);
    }

    [STATestMethod]
    [DataRow(1.0)]
    [DataRow(1.25)]
    [DataRow(1.5)]
    [DataRow(2.0)]
    public void VPetRendering_UsesPackagedActions_AndSharesNativeAndWpfHitGeometry(double scale)
    {
        using var f = new Fixture();
        f.Enable("vpet");
        f.Invoke("SetDesktopPetPosition", 300.0, 200.0, true);
        f.Measure(scale);
        Assert.IsTrue(f.Hit(384, 284));
        Assert.IsFalse(f.Hit(301, 201));
        Assert.AreSame(f.Pet, f.Window.RootGrid.InputHitTest(new Point(384, 284)));
        var icon = new Border { Width = 168, Height = 168, Background = Brushes.White };
        Canvas.SetLeft(icon, 300);
        Canvas.SetTop(icon, 200);
        f.Window.IconCanvas.Children.Add(icon);
        f.Measure(scale);
        Assert.AreSame(icon, f.Window.RootGrid.InputHitTest(new Point(384, 284)));
        f.Window.IconCanvas.Children.Remove(icon);

        var actions = new Action[] { () => { }, f.Pet.ReactToTouch,
            () => AdvanceUntil(f.Pet, "touchLoop"), () => AdvanceUntil(f.Pet, "touchEnd"),
            () => f.Pet.SetDragging(true), () => AdvanceUntil(f.Pet, "raisedLoop"),
            () => f.Pet.SetDragging(false), f.Pet.Rest, () => AdvanceUntil(f.Pet, "sleepLoop"), f.Pet.WakeUp };
        foreach (Action action in actions)
        {
            action();
            f.Measure(scale);
            VPetAnimation.Frame frame = f.Pet.CurrentVPetFrame;
            Assert.IsTrue(frame.Image.IsFrozen);
            Assert.IsTrue(frame.Alpha.Any(alpha => alpha > 32));
            Assert.IsTrue(frame.Alpha.Any(alpha => alpha == 0));
            for (int y = 4; y < 168; y += 8)
            for (int x = 4; x < 168; x += 8)
            {
                bool expected = frame.Alpha[(int)(y * 192.0 / 168) * 192 + (int)(x * 192.0 / 168)] > 32;
                Assert.AreEqual(expected, f.Hit(300 + x, 200 + y));
                Assert.AreEqual(expected, f.Pet.InputHitTest(new Point(x, y)) != null);
            }
            f.RenderVPet(scale);
        }
        f.Invoke("SetDesktopPetPosition", 600.0, 200.0, true);
        f.Measure(scale);
        Assert.IsFalse(f.Hit(384, 284));
        int frames = VPetAnimation.ClipNames.Sum(name => VPetAnimation.GetClip(name).Frames.Length);
        Assert.AreEqual(67, frames);
        using var license = new StreamReader(VPetAnimation.OpenResource("ThirdParty/VPet-ANIMATION-LICENSE.txt"));
        StringAssert.Contains(license.ReadToEnd(), "https://github.com/LorisYounger/VPet");
    }

    [STATestMethod]
    public void ScenePreference_RoundTrips_PreservesCharacterPosition_AndKeepsOldLayoutsStandalone()
    {
        using var f = new Fixture();
        Assert.IsFalse(JsonSerializer.Deserialize<AppLayoutData>("{\"Version\":19}")!.DesktopPet.ShowScene);
        f.Enable("vpet");
        f.Invoke("SetDesktopPetPosition", 400.0, 300.0, true);
        ContextMenu menu = f.Pet.ContextMenu;
        MenuItem scene = SceneChoice(menu);
        scene.IsChecked = true;
        scene.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        f.Measure(1);
        Assert.IsTrue(f.Layout.DesktopPet.ShowScene);
        Assert.AreEqual(360, f.Pet.ActualWidth);
        Assert.AreEqual(new Point(232, 163), f.Invoke("GetDesktopPetPosition"));
        Assert.AreEqual(new Rect(168, 137, 168, 168), f.Pet.CharacterBounds);
        f.Invoke("SetDesktopPetVisible", false);
        AppLayoutData saved = LayoutJsonSerializer.Deserialize(JsonSerializer.Serialize(f.Layout)).Layout;
        Assert.IsTrue(saved.DesktopPet.ShowScene);
        Assert.IsFalse(saved.DesktopPet.IsVisible);
        Assert.IsFalse(f.Pet.AnimationRunning);
        f.Invoke("InitializeDesktopPet");
        f.Window.DesktopPetToggle.ContextMenu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.IsTrue(SceneChoice(f.Window.DesktopPetToggle.ContextMenu).IsChecked);
        f.Invoke("SetDesktopPetScene", false);
        f.Measure(1);
        Assert.AreEqual(new Point(400, 300), f.Invoke("GetDesktopPetPosition"));
        Assert.AreEqual(168, f.Pet.Width);
        Assert.AreEqual(Visibility.Collapsed, f.Pet.Visibility);
    }

    [STATestMethod]
    [DataRow(1.0, "vpet")]
    [DataRow(1.25, "vpet")]
    [DataRow(1.5, "vpet")]
    [DataRow(2.0, "vpet")]
    [DataRow(1.0, "pixelpaws")]
    [DataRow(2.0, "pixelpaws")]
    public void SceneRendering_AlignsCharacters_AndSharesTransparentHitGeometry(double scale, string character)
    {
        using var f = new Fixture();
        f.Enable(character);
        f.Invoke("SetDesktopPetScene", true);
        f.Invoke("SetDesktopPetPosition", 300.0, 200.0, true);
        f.Measure(scale);
        Assert.AreEqual(360, f.Pet.ActualWidth);
        Assert.IsTrue(DesktopPetScene.Background.Image.IsFrozen);
        Assert.IsTrue(DesktopPetScene.Foreground.Image.IsFrozen);
        Assert.IsTrue(f.Hit(420, 350), "树冠必须能收到鼠标输入。");
        Assert.IsFalse(f.Pet.ContainsCharacterPoint(new Point(120, 150)), "树冠不能被当成摸头目标。");
        Assert.IsFalse(f.Hit(301, 201), "场景透明留白必须穿透。");
        Assert.IsFalse(f.Hit(630, 330), "角色之外的场景空白必须穿透。");
        Assert.IsTrue(f.Pet.ContainsCharacterPoint(character == "vpet" ? new Point(252, 221) : new Point(252, 267)));
        for (int y = 5; y < 360; y += 10)
        for (int x = 5; x < 360; x += 10)
            Assert.AreEqual(f.Hit(300 + x, 200 + y), f.Pet.InputHitTest(new Point(x, y)) != null);
        var icon = new Border { Width = 100, Height = 100, Background = Brushes.White };
        Canvas.SetLeft(icon, 390);
        Canvas.SetTop(icon, 300);
        f.Window.IconCanvas.Children.Add(icon);
        f.Measure(scale);
        Assert.AreSame(icon, f.Window.RootGrid.InputHitTest(new Point(420, 350)), "图标仍在场景上方。");
        f.Window.IconCanvas.Children.Remove(icon);
        f.RenderScene(scale);
        long generation = f.Field<long>("_layoutSaveGeneration");
        Rect bounds = f.Pet.CharacterBounds;
        object timer = typeof(DesktopPetWidget).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Pet)!;
        f.Pet.Rest();
        if (character == "vpet") AdvanceUntil(f.Pet, "sleepLoop");
        f.Measure(scale);
        f.RenderScene(scale);
        Assert.AreEqual(bounds, f.Pet.CharacterBounds, "入睡时沿用同一角色画布，不能裁边造成漂移。");
        Assert.AreEqual(generation, f.Field<long>("_layoutSaveGeneration"));
        Assert.AreSame(timer, typeof(DesktopPetWidget).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Pet));
        f.Invoke("SetDesktopPetVisible", false);
        Assert.IsFalse(f.Hit(420, 350));
        Assert.IsFalse(f.Pet.AnimationRunning);
    }

    [STATestMethod]
    public void SceneDrag_CancelToggleAndMonitorRemoval_KeepWholeSceneInBounds()
    {
        using var f = new Fixture();
        f.Enable("vpet");
        f.Invoke("SetDesktopPetScene", true);
        f.Invoke("SetDesktopPetPosition", 900.0, 620.0, true);
        Assert.AreEqual(new Point(640, 340), f.Invoke("GetDesktopPetPosition"));
        f.BeginFakeDrag(new Point(300, 200), new Point(500, 320));
        Assert.AreEqual("raisedStart", f.Pet.CurrentClip);
        f.Invoke("CompleteDesktopPetDrag", true);
        Assert.AreEqual("fall", f.Pet.CurrentClip);
        Assert.AreEqual(500, f.Layout.DesktopPet.X);
        f.BeginFakeDrag(new Point(300, 200), new Point(500, 320));
        f.Invoke("SetDesktopPetScene", false);
        Assert.IsFalse(f.Field<bool>("_isDesktopPetDragging"));
        Assert.AreEqual(new Point(468, 337), f.Invoke("GetDesktopPetPosition"), "关闭场景应先撤销未提交拖动，再保留角色位置。");
        f.Invoke("SetDesktopPetScene", true);
        f.Invoke("SetDesktopPetCharacter", "pixelpaws");
        f.Measure(1);
        Assert.AreEqual(360, f.Pet.ActualWidth);
        Assert.AreEqual(new Rect(196, 192, 112, 112), f.Pet.CharacterBounds);
        DesktopGeometry dual = new([
            Monitor("PRIMARY", new Rect(0, 0, 1000, 700), true),
            Monitor("SECONDARY", new Rect(1000, 0, 800, 700), false)]);
        f.Layout.DesktopPet.X = 1440;
        f.Layout.DesktopPet.Y = 340;
        Assert.IsTrue((bool)f.Invoke("RemapDesktopPet", dual, f.Geometry)!);
        f.Invoke("ApplyDesktopPetPosition");
        Assert.AreEqual(640, f.Layout.DesktopPet.X);
        Assert.AreEqual(340, f.Layout.DesktopPet.Y);
        f.BeginFakeDrag(new Point(300, 200), new Point(500, 320));
        f.Set("_organizerPaused", true);
        f.Invoke("UpdateDesktopPetVisibility");
        Assert.AreEqual(new Point(300, 200), f.Invoke("GetDesktopPetPosition"));
        Assert.IsFalse(f.Pet.AnimationRunning);
    }

    [STATestMethod]
    public void SceneTap_DoesNotTriggerCharacterAction_WhileCharacterTapDoes()
    {
        using var f = new Fixture();
        f.Set("_isAttachedToDesktop", true);
        StudyPetChatWindow? chat = null;
        f.Window.PresentPetChat = window => chat = window;
        f.Enable("vpet");
        f.Invoke("SetDesktopPetScene", true);
        f.Pet.Rest();
        AdvanceUntil(f.Pet, "sleepLoop");
        var e = new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0,
            System.Windows.Input.MouseButton.Left) { RoutedEvent = System.Windows.Input.Mouse.PreviewMouseUpEvent };
        f.Set("_isDesktopPetDragging", true);
        f.Set("_desktopPetDragMoved", false);
        f.Set("_desktopPetDragCharacter", false);
        f.Invoke("DesktopPet_MouseUp", f.Pet, e);
        Assert.AreEqual("sleepLoop", f.Pet.CurrentClip);
        Assert.IsNull(chat);
        f.Set("_isDesktopPetDragging", true);
        f.Set("_desktopPetDragCharacter", true);
        f.Invoke("DesktopPet_MouseUp", f.Pet, e);
        Assert.AreEqual("sleepEnd", f.Pet.CurrentClip);
        Assert.IsNotNull(chat);
        chat.Close();
        AdvanceUntil(f.Pet, "touchStart");
    }

    private static void SaveFallPreview(List<(BitmapSource Image, int Milliseconds)> frames, string name, string folder = "artifacts/pet-fall-v3")
    {
        string directory = Path.Combine(TestProjectFiles.Root, folder);
        Directory.CreateDirectory(directory);
        var encoder = new GifBitmapEncoder();
        int size = frames[0].Image.PixelWidth;
        int rows = Math.Max(4, (frames.Count + 5) / 6);
        var contact = new DrawingVisual();
        using (DrawingContext grid = contact.RenderOpen())
        {
            for (int i = 0; i < frames.Count; i++)
            {
                var bitmap = TransparentGifFrame(frames[i].Image);
                var metadata = new BitmapMetadata("gif");
                metadata.SetQuery("/grctlext/Delay", (ushort)Math.Max(1, Math.Round(frames[i].Milliseconds / 10.0)));
                metadata.SetQuery("/grctlext/Disposal", (byte)2);
                encoder.Frames.Add(BitmapFrame.Create(bitmap, null, metadata, null));
                grid.DrawImage(frames[i].Image, new Rect(i % 6 * size, i / 6 * size, size, size));
            }
        }
        using var encoded = new MemoryStream();
        encoder.Save(encoded);
        byte[] gif = encoded.ToArray();
        int headerLength = 13 + ((gif[10] & 0x80) != 0 ? 3 * (1 << ((gif[10] & 7) + 1)) : 0);
        // GIF 的循环扩展；帧时值来自上面实际控件的计时器。
        byte[] loop = [0x21, 0xff, 0x0b, 0x4e, 0x45, 0x54, 0x53, 0x43, 0x41, 0x50, 0x45, 0x32, 0x2e, 0x30, 3, 1, 0, 0, 0];
        using (var output = File.Create(Path.Combine(directory, name + ".gif")))
        {
            output.Write(gif, 0, headerLength);
            output.Write(loop);
            int offset = headerLength, frame = 0, elapsed = 0, encodedTime = 0;
            int EndSubBlocks(int position)
            {
                while (position < gif.Length && gif[position] != 0) position += gif[position] + 1;
                if (position >= gif.Length) throw new InvalidDataException("Incomplete GIF data.");
                return position + 1;
            }
            // WPF 编码器可能忽略多帧延时元数据；按实际帧时值重写图形控制扩展。
            while (offset < gif.Length)
            {
                int start = offset;
                if (gif[offset] == 0x21)
                {
                    byte label = gif[offset + 1];
                    offset = EndSubBlocks(offset + 2);
                    if (label != 0xf9) output.Write(gif, start, offset - start);
                }
                else if (gif[offset] == 0x2c)
                {
                    elapsed += frames[frame++].Milliseconds;
                    int nextTime = (int)Math.Round(elapsed / 10.0, MidpointRounding.AwayFromZero);
                    int delay = Math.Max(1, nextTime - encodedTime);
                    encodedTime += delay;
                    // Disposal=2 清除前帧，同时明确使用调色板 0 号透明色，避免预览方块。
                    output.Write([0x21, 0xf9, 4, 9, (byte)(delay & 255), (byte)(delay >> 8), 0, 0]);
                    byte flags = gif[offset + 9];
                    offset += 10 + ((flags & 0x80) != 0 ? 3 * (1 << ((flags & 7) + 1)) : 0);
                    offset = EndSubBlocks(offset + 1);
                    output.Write(gif, start, offset - start);
                }
                else if (gif[offset] == 0x3b)
                {
                    output.WriteByte(0x3b);
                    break;
                }
                else throw new InvalidDataException("Unexpected GIF block.");
            }
            Assert.AreEqual(frames.Count, frame);
        }
        var decoded = new GifBitmapDecoder(new Uri(Path.Combine(directory, name + ".gif")),
            BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        Assert.AreEqual(frames.Count, decoded.Frames.Count);
        for (int i = 0; i < frames.Count; i++)
            if (BgraPixels(frames[i].Image)[3] < 128)
                Assert.AreEqual(0, BgraPixels(decoded.Frames[i])[3], "透明预览经过 GIF 编码后不能变成不透明方块。");
        int decodedTime = decoded.Frames.Sum(frame => Convert.ToInt32(((BitmapMetadata)frame.Metadata).GetQuery("/grctlext/Delay")) * 10);
        Assert.IsTrue(Math.Abs(decodedTime - frames.Sum(frame => frame.Milliseconds)) <= 5,
            "GIF 总时长须与实际控件一致，仅允许厘秒精度误差。");
        var sheet = new RenderTargetBitmap(size * 6, size * rows, 96, 96, PixelFormats.Pbgra32);
        sheet.Render(contact);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(sheet));
        using var stream = File.Create(Path.Combine(directory, name + ".png"));
        png.Save(stream);
    }

    private static BitmapSource TransparentGifFrame(BitmapSource image)
    {
        var colors = new List<Color> { Colors.Transparent };
        colors.AddRange(new BitmapPalette(image, 255).Colors.Where(c => c.A > 0)
            .Select(c => Color.FromRgb(c.R, c.G, c.B)).Distinct().Take(255));
        if (colors.Count == 1) colors.Add(Colors.Black);
        byte[] pixels = BgraPixels(image), indices = new byte[image.PixelWidth * image.PixelHeight];
        var cache = new Dictionary<int, byte>();
        for (int i = 0; i < indices.Length; i++)
        {
            int p = i * 4;
            if (pixels[p + 3] < 128) continue;
            int rgb = pixels[p + 2] << 16 | pixels[p + 1] << 8 | pixels[p];
            if (!cache.TryGetValue(rgb, out byte closest))
            {
                int distance = int.MaxValue;
                for (int c = 1; c < colors.Count; c++)
                {
                    int r = pixels[p + 2] - colors[c].R, g = pixels[p + 1] - colors[c].G, b = pixels[p] - colors[c].B;
                    int candidate = r * r + g * g + b * b;
                    if (candidate < distance) { distance = candidate; closest = (byte)c; }
                }
                cache[rgb] = closest;
            }
            indices[i] = closest;
        }
        return BitmapSource.Create(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Indexed8,
            new BitmapPalette(colors), indices, image.PixelWidth);
    }

    private static byte[] BgraPixels(BitmapSource image)
    {
        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        converted.CopyPixels(pixels, image.PixelWidth * 4, 0);
        return pixels;
    }

    [STATestMethod]
    public void BlackWave_DoesNotCompositeAnExtraEyeBesideTheFace()
    {
        using var f = new Fixture(); f.Enable("black-haired");
        var wave = VPetAnimation.GetClip("black-haired", "wave");
        double standingEyeSeparation = 0;
        for (int frameIndex = 0; frameIndex < wave.Frames.Length; frameIndex++)
        {
            byte[] pixels = BgraPixels(wave.Frames[frameIndex].Image);
            var iris = new bool[256 * 256];
            for (int y = 45; y < 87; y++)
            for (int x = 90; x < 169; x++)
            {
                int p = (y * 256 + x) * 4;
                iris[y * 256 + x] = pixels[p + 3] > 128 && pixels[p + 2] > 90
                    && pixels[p + 2] > pixels[p + 1] * 1.5 && pixels[p + 2] > pixels[p] * 1.3;
            }
            var eyes = new List<Point>();
            for (int pixel = 0; pixel < iris.Length; pixel++)
            {
                if (!iris[pixel]) continue;
                var pending = new Stack<int>();
                pending.Push(pixel); iris[pixel] = false;
                int area = 0;
                double momentX = 0, momentY = 0;
                while (pending.TryPop(out int current))
                {
                    area++;
                    int x = current % 256, y = current / 256;
                    momentX += x; momentY += y;
                    for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || nx >= 256 || ny < 0 || ny >= 256) continue;
                        int next = ny * 256 + nx;
                        if (iris[next]) { iris[next] = false; pending.Push(next); }
                    }
                }
                // Ignore antialiased eye-corner specks; the broken hand mask
                // retained a separate 4–8px iris from the discarded face.
                if (area >= 4)
                {
                    eyes.Add(new Point(momentX / area, momentY / area));
                    Assert.IsTrue(area <= 32,
                        $"第 {frameIndex} 帧虹膜区域异常增大，不能把旧眼睛合并叠在当前眼睛上。");
                }
            }
            Assert.IsTrue(eyes.Count <= 2,
                $"第 {frameIndex} 帧出现 {eyes.Count} 块虹膜区域，手部遮罩不能留下另一张脸的眼睛。");
            if (eyes.Count == 2)
            {
                double separation = (eyes[0] - eyes[1]).Length;
                if (frameIndex == 0) standingEyeSeparation = separation;
                Assert.IsTrue(standingEyeSeparation > 0 && separation >= standingEyeSeparation * .85
                    && separation <= standingEyeSeparation * 1.15,
                    "头部可以侧倾，但不能用另一张脸的眼睛覆盖原眼，突然改变双眼间距。");
            }
        }
    }

    [STATestMethod]
    public void BlackWave_MaintainsHeadAndLegVolumeAndNeckHeightThroughoutGreeting()
    {
        using var f = new Fixture(); f.Enable("black-haired");
        var wave = VPetAnimation.GetClip("black-haired", "wave");
        var legAreas = new List<int>();
        var hairAreas = new List<int>();
        foreach (var frame in wave.Frames)
        {
            byte[] pixels = BgraPixels(frame.Image);
            int legs = 0, hair = 0, collarPixels = 0;
            double collarY = 0;
            for (int y = 0; y < 256; y++)
            for (int x = 0; x < 256; x++)
            {
                int p = (y * 256 + x) * 4;
                if (pixels[p + 3] <= 128) continue;
                // This band excludes hands, jacket and shoes: a gentle wave
                // must not inflate the trouser legs when the hand comes down.
                if (y is >= 182 and < 226) legs++;
                // Brown hair excludes the raised hand and tolerates head tilt.
                // This catches the small-head entry and large-head return in v5.
                if (y < 89 && pixels[p + 2] is > 35 and < 120
                    && pixels[p + 2] > pixels[p + 1] * 1.05 && pixels[p + 1] > pixels[p]) hair++;
                if (y is >= 88 and < 115 && x is >= 110 and < 155
                    && pixels[p + 2] > 100 && pixels[p + 2] > pixels[p + 1] * 1.5)
                { collarPixels++; collarY += y; }
            }
            legAreas.Add(legs);
            hairAreas.Add(hair);
            Assert.IsTrue(collarPixels > 5, "领口必须保持清晰可见。");
            Assert.IsTrue(collarY / collarPixels is >= 92 and <= 98.5,
                "轻微侧身不能让脖颈突然下沉、上身变短。");
        }
        Assert.IsTrue(hairAreas.Min() > 1500 && hairAreas.Max() <= hairAreas.Min() * 1.12,
            $"头发轮廓体积漂移过大：{hairAreas.Min()}..{hairAreas.Max()} 像素。");
        Assert.IsTrue(legAreas.Max() <= legAreas.Min() * 1.05,
            $"裤腿体积漂移过大：{legAreas.Min()}..{legAreas.Max()} 像素。");
        for (int i = 1; i < legAreas.Count; i++)
            Assert.IsTrue(Math.Abs(legAreas[i] - legAreas[i - 1]) <= legAreas[i - 1] * .045,
                "相邻姿势的裤腿不能突然变粗或变细。");
    }

    [STATestMethod]
    public void BlackWave_SoftensExpressionDuringGreeting()
    {
        using var f = new Fixture(); f.Enable("black-haired");
        var wave = VPetAnimation.GetClip("black-haired", "wave");
        var visibleIrisPixels = new List<int>();
        foreach (var frame in wave.Frames)
        {
            byte[] pixels = BgraPixels(frame.Image);
            int count = 0;
            for (int y = 45; y < 87; y++)
            for (int x = 90; x < 169; x++)
            {
                int p = (y * 256 + x) * 4;
                // The character's red-brown irises disappear when the greeting
                // softens into a closed-eye smile. Moving the same face cannot pass.
                if (pixels[p + 3] > 128 && pixels[p + 2] > 90
                    && pixels[p + 2] > pixels[p + 1] * 1.5 && pixels[p + 2] > pixels[p] * 1.3)
                    count++;
            }
            visibleIrisPixels.Add(count);
        }
        Assert.IsTrue(visibleIrisPixels.Max() >= 20, "睁眼姿势必须实际显示原角色的双眼。");
        Assert.IsTrue(visibleIrisPixels.Min() < visibleIrisPixels.Max() * .4,
            "招手中应出现放松的闭眼笑，不能一直平移同一张面无表情的脸。");
    }

    [STATestMethod]
    public void BlackWave_EngagesHeadAndTorso_WithStableFeetAndOriginalStandingEndpoints()
    {
        using var f = new Fixture(); f.Enable("black-haired");
        var idle = VPetAnimation.GetClip("black-haired", "idle").Frames[0];
        var wave = VPetAnimation.GetClip("black-haired", "wave");
        byte[] original = BgraPixels(idle.Image);
        CollectionAssert.AreEqual(original, BgraPixels(wave.Frames[0].Image), "挥手应从原来的站姿起手。");
        CollectionAssert.AreEqual(original, BgraPixels(wave.Frames[^1].Image), "收手后应回到同一站姿。");
        var armPoses = new HashSet<string>();
        var headPoses = new HashSet<string>();
        var torsoPoses = new HashSet<string>();
        var headCenters = new List<double>();
        foreach (var frame in wave.Frames)
        {
            byte[] pixels = BgraPixels(frame.Image);
            var arm = new List<byte>();
            var head = new List<byte>();
            var torso = new List<byte>();
            int footLeft = 256, footRight = 0, footBottom = 0;
            double headMass = 0, headMoment = 0;
            double leftFootMass = 0, leftFootMoment = 0, rightFootMass = 0, rightFootMoment = 0;
            for (int y = 0; y < 256; y++)
            for (int x = 0; x < 256; x++)
            {
                int pixel = (y * 256 + x) * 4;
                if (x < 116 && y >= 66 && y < 177) arm.AddRange(pixels.AsSpan(pixel, 4).ToArray());
                if (x >= 116 && x < 146 && y >= 35 && y < 80) head.AddRange(pixels.AsSpan(pixel, 4).ToArray());
                if (x >= 118 && x < 146 && y >= 103 && y < 148) torso.AddRange(pixels.AsSpan(pixel, 4).ToArray());
                if (y is >= 35 and < 65) { headMass += pixels[pixel + 3]; headMoment += x * pixels[pixel + 3]; }
                if (y >= 228 && pixels[pixel + 3] > 128)
                { footLeft = Math.Min(footLeft, x); footRight = Math.Max(footRight, x); footBottom = Math.Max(footBottom, y); }
                if (y is >= 230 and < 242 && x is >= 80 and < 180)
                {
                    if (x < 129) { leftFootMass += pixels[pixel + 3]; leftFootMoment += x * pixels[pixel + 3]; }
                    else { rightFootMass += pixels[pixel + 3]; rightFootMoment += x * pixels[pixel + 3]; }
                }
            }
            armPoses.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(arm.ToArray())));
            headPoses.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(head.ToArray())));
            torsoPoses.Add(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(torso.ToArray())));
            Assert.IsTrue(headMass > 0);
            headCenters.Add(headMoment / headMass);
            Assert.IsTrue(footBottom is >= 239 and <= 243, "身体参与挥手时仍需站稳，不上下漂浮。");
            Assert.IsTrue((footLeft + footRight) / 2.0 is >= 124 and <= 134, "重心变化不能让脚底随身体整体横移。");
            Assert.IsTrue(leftFootMass > 0 && rightFootMass > 0, "侧身时双脚仍应落地。");
            Assert.IsTrue(leftFootMoment / leftFootMass is >= 111 and <= 117
                && rightFootMoment / rightFootMass is >= 143 and <= 150,
                "鞋子可以随重心转向，但两个落点不能向相反方向滑开。");
            Assert.AreEqual(0, frame.Alpha[0], "挥手素材保持真正透明，不引入预览底色方块。");
        }
        Assert.IsTrue(armPoses.Count >= 10, "挥手需要连续的抬臂、摆腕和收手姿势。");
        Assert.IsTrue(headPoses.Count >= 6, "头部应跟随招手，不能像旧版一样固定原图。");
        Assert.IsTrue(torsoPoses.Count >= 6, "肩膀和躯干应参与挥手，不能只贴一条活动手臂。");
        Assert.IsTrue(headCenters.Max() - headCenters.Min() is >= 4 and <= 10, "头部跟随需实际可见，也不能夸张摇摆。");
        for (int i = 1; i < headCenters.Count; i++)
            Assert.IsTrue(Math.Abs(headCenters[i] - headCenters[i - 1]) / wave.Milliseconds[i - 1] <= .06,
                "侧身时头部可以转移重心，但相邻姿势位移不能超过每秒 60 个源像素。");
        Assert.IsTrue(wave.Milliseconds.Sum() is >= 1500 and <= 2400, "给起手、重心变化和收手留出自然节奏。");
    }

    [STATestMethod]
    [DataRow(false, 1)]
    [DataRow(false, 2)]
    [DataRow(true, 1)]
    public void BlackWave_ActualControlRendersWholeBodyAndReturnsWithoutOffset(bool scene, int scale)
    {
        using var f = new Fixture(); f.Enable("black-haired");
        f.Invoke("SetDesktopPetScene", scene);
        f.Invoke("SetDesktopPetPosition", 300.0, 200.0, true);
        f.Measure(scale);
        int size = (int)f.Pet.Width;
        var timer = (DispatcherTimer)typeof(DesktopPetWidget).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Pet)!;
        BitmapSource Capture()
        {
            f.Window.RootGrid.UpdateLayout();
            var image = new RenderTargetBitmap(1000 * scale, 700 * scale, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            Brush background = f.Window.RootGrid.Background;
            try { f.Window.RootGrid.Background = null; f.Window.RootGrid.UpdateLayout(); image.Render(f.Window.RootGrid); }
            finally { f.Window.RootGrid.Background = background; }
            return new CroppedBitmap(image, new Int32Rect(300 * scale, 200 * scale, size * scale, size * scale));
        }
        byte[] idle = BgraPixels(Capture());
        Assert.IsTrue(Enumerable.Range(0, idle.Length / 4).Count(i => idle[i * 4 + 3] > 128) > 1000,
            "控件预览必须实际显示角色，空白截图不能通过首尾一致检查。");
        var preview = new List<(BitmapSource Image, int Milliseconds)> { (Capture(), 450) };
        f.Pet.Wave();
        while (f.Pet.CurrentClip == "wave" && preview.Count < 40)
        {
            var frame = Capture();
            Assert.AreEqual(0, BgraPixels(frame)[3], "实际渲染仍需保留透明背景。");
            preview.Add((frame, (int)timer.Interval.TotalMilliseconds));
            f.Pet.AdvanceAnimation();
        }
        Assert.AreEqual("idle", f.Pet.CurrentClip);
        Assert.IsTrue(preview.Skip(1).Any(frame => !BgraPixels(frame.Image).SequenceEqual(idle)), "必须实际绘制挥手变化。");
        CollectionAssert.AreEqual(idle, BgraPixels(Capture()), "收手后不能留下缩放、身体偏移或表情跳变。");
        Assert.IsTrue(f.Pet.CharacterMotionTransform.IsIdentity, "挥手依靠真实姿势，不通过摇晃整个控件模拟。");
        if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_MOTION_QA") == "1")
        {
            preview.Add((Capture(), 800));
            SaveFallPreview(preview, scene ? "wave-scene" : scale == 1 ? "wave-native" : "wave-large", "artifacts/black-wave-drawn-v1/control-preview");
        }
    }

    [STATestMethod]
    public void PetPreviewExport_PreservesTransparentBackgroundAndEmptyContactCells()
    {
        var pixels = new byte[4 * 4 * 4];
        pixels[5 * 4 + 2] = 255; pixels[5 * 4 + 3] = 255;
        var image = BitmapSource.Create(4, 4, 96, 96, PixelFormats.Bgra32, null, pixels, 16);
        string folder = PetLibraryTestEnvironment.RunDirectory;
        SaveFallPreview([(image, 70), (image, 130)], "alpha", folder);
        var gif = new GifBitmapDecoder(new Uri(Path.Combine(folder, "alpha.gif")),
            BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        foreach (var frame in gif.Frames)
        {
            byte[] decoded = BgraPixels(frame);
            Assert.AreEqual(0, decoded[3], "透明角落不能被预览底色填满。");
            Assert.AreEqual(255, decoded[5 * 4 + 3], "去掉底色不能同时抹掉角色。");
        }
        var contact = BitmapFrame.Create(new Uri(Path.Combine(folder, "alpha.png")),
            BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        Assert.AreEqual(0, BgraPixels(contact)[^1], "联系表未占用格子应透明，不能出现白块。");
    }

    [STATestMethod]
    [DataRow("black-haired", false, 1.0)]
    [DataRow("pink-haired", true, 1.5)]
    [DataRow("black-haired", true, 2.0)]
    public void ImportedCharacters_AnimateAllTransitions_KeepTransparencyAndReuseFrames(string id, bool scene, double scale)
    {
        using var f = new Fixture();
        f.Enable(id);
        f.Invoke("SetDesktopPetScene", scene);
        f.Invoke("SetDesktopPetPosition", 300.0, 200.0, true);
        f.Measure(scale);
        Assert.AreEqual(id, f.Pet.CharacterId);
        Assert.AreEqual(scene ? 360 : 168, f.Pet.Width);
        var idle = VPetAnimation.GetClip(id, "idle");
        Assert.AreSame(idle.Frames[0], VPetAnimation.GetClip(id, "touchEnd").Frames[^1]);
        CollectionAssert.AreEqual(idle.Frames[0].Alpha, idle.Frames[3].Alpha, "眨眼不得改变身体轮廓。");
        long generation = f.Field<long>("_layoutSaveGeneration");
        Assert.IsFalse(f.Pet.ContainsCharacterPoint(new Point(0, 0)));
        string[] clips = ["idle", "wave", "touchStart", "touchLoop", "touchEnd", "raisedStart", "raisedLoop", "raisedEnd", "sleepStart", "sleepLoop", "sleepEnd"];
        foreach (string name in clips)
        {
            var clip = VPetAnimation.GetClip(id, name);
            Assert.AreSame(clip, VPetAnimation.GetClip(id, name));
            Assert.AreEqual(clip.Frames.Length, clip.Milliseconds.Length);
            Assert.IsTrue(clip.Milliseconds.All(ms => ms >= 30 && ms <= 3000));
            foreach (var frame in clip.Frames)
            {
                Assert.IsTrue(frame.Image.IsFrozen);
                Assert.AreEqual(256, frame.Image.PixelWidth);
                Assert.IsTrue(frame.Alpha.Count(a => a == 0) > frame.Alpha.Length * .55, "周围留白必须真正透明。");
                Assert.IsTrue(frame.Alpha.Count(a => a > 230) > 1800, "不能交付空帧。");
                Assert.IsTrue(Enumerable.Range(0, 256).All(i => frame.Alpha[i] == 0 && frame.Alpha[255*256+i] == 0), "上下边缘不能截断人物。");
            }
        }
        f.Pet.Wave(); Assert.AreEqual("wave", f.Pet.CurrentClip); AdvanceUntil(f.Pet, "idle");
        f.Pet.ReactToTouch(); AdvanceUntil(f.Pet, "touchLoop"); AdvanceUntil(f.Pet, "idle");
        f.Pet.SetDragging(true); AdvanceUntil(f.Pet, "raisedLoop");
        var released = f.Pet.CurrentVPetFrame;
        f.Pet.SetDragging(false);
        Assert.AreEqual("fall", f.Pet.CurrentClip);
        Assert.AreSame(released, f.Pet.CurrentVPetFrame);
        f.Pet.AdvanceAnimation();
        Assert.IsTrue(f.Pet.CharacterMotionTransform.OffsetY > 0);
        Assert.AreEqual(0, f.Pet.CharacterMotionTransform.M12, "新角色应竖直下落，不额外旋转。");
        AdvanceUntil(f.Pet, "raisedEnd"); AdvanceUntil(f.Pet, "idle");
        Assert.IsTrue(f.Pet.CharacterMotionTransform.IsIdentity);
        f.Pet.Rest(); AdvanceUntil(f.Pet, "sleepLoop");
        f.Pet.Wave(); Assert.AreEqual("sleepEnd", f.Pet.CurrentClip);
        AdvanceUntil(f.Pet, "wave"); AdvanceUntil(f.Pet, "idle");
        f.Pet.SetDragging(true); f.Pet.SetDragging(false); f.Pet.ReactToTouch();
        Assert.AreEqual("touchStart", f.Pet.CurrentClip);
        Assert.IsTrue(f.Pet.CharacterMotionTransform.IsIdentity);
        Assert.AreEqual(generation, f.Field<long>("_layoutSaveGeneration"), "动作不得写回布局。");
        f.Invoke("SetDesktopPetVisible", false);
        Assert.IsFalse(f.Pet.AnimationRunning);
        f.Pet.SetCharacter("pixelpaws");
        Assert.AreEqual("idle", f.Pet.CurrentClip);
    }

    [STATestMethod]
    [DataRow(1.0)]
    [DataRow(1.5)]
    [DataRow(2.0)]
    public void PinkScene_PreservesTransparentDesktopArea_AndWaveFootAnchor(double scale)
    {
        using var f = new Fixture();
        f.Enable("pink-haired");
        f.Invoke("SetDesktopPetScene", true);
        f.Measure(scale);
        var scene = DesktopPetScene.BackgroundFor("pink-haired");
        Assert.AreSame(scene, DesktopPetScene.BackgroundFor("pink-haired"));
        Assert.IsTrue(scene.Image.IsFrozen);
        Assert.IsFalse(DesktopPetScene.HasForeground("pink-haired"));
        Assert.IsTrue(scene.Alpha.Count(a => a == 0) > scene.Alpha.Length * .5);
        Assert.IsFalse(f.Pet.ContainsOpaquePoint(new Point(180, 30)), "屋檐上方必须穿透桌面，不能保留照片矩形。");
        Assert.IsTrue(f.Pet.ContainsOpaquePoint(new Point(180, 220)), "城楼实体仍能拖动。");
        int width = scene.Image.PixelWidth;
        for (int y = 0; y < 360; y += 5)
        for (int x = 0; x < 360; x += 5)
        {
            bool background = scene.Alpha[(int)(y * scene.Image.PixelHeight / 360.0) * width + (int)(x * width / 360.0)] > 32;
            Assert.AreEqual(background || f.Pet.ContainsCharacterPoint(new Point(x, y)),
                f.Pet.ContainsOpaquePoint(new Point(x, y)), "透明命中必须与新场景和人物一致。");
        }
        var idle = VPetAnimation.GetClip("pink-haired", "idle").Frames[0];
        var wave = VPetAnimation.GetClip("pink-haired", "wave");
        Assert.AreEqual(7, wave.Frames.Distinct().Count(), "六张新挥手姿势加回到待机，不能沿用整人旋转帧。");
        static int FootRow(VPetAnimation.Frame frame) => Array.FindLastIndex(frame.Alpha, a => a > 230) / 256;
        foreach (var frame in wave.Frames)
            Assert.IsTrue(Math.Abs(FootRow(frame) - FootRow(idle)) <= 2, "挥手时不能上下跳脚。");
        f.Invoke("SetDesktopPetScene", false);
        Assert.AreEqual(168, f.Pet.Width);
        Assert.IsFalse(f.Pet.SceneEnabled);
    }

    [STATestMethod]
    public void PinkScene_PickerDefaultsNewSelectionToScene_AndRespectsSavedOptOut()
    {
        var picker = new DesktopPetPicker("vpet", true, false);
        picker.Characters.SelectedValue = "pink-haired";
        Assert.IsTrue(picker.SceneSelected);
        Assert.AreEqual("透明夕阳城楼", picker.ShowScene.ToolTip);
        Assert.AreSame(VPetAnimation.GetClip("pink-haired", "idle").Frames[0].Image,
            DesktopPetCatalog.Preview("pink-haired"), "角色卡片不再绑定配套背景。");
        var reopened = new DesktopPetPicker("pink-haired", true, false);
        Assert.IsFalse(reopened.SceneSelected, "重新打开不能覆盖用户关闭背景的决定。");
        using var f = new Fixture();
        f.Enable("vpet");
        f.Invoke("SetDesktopPetCharacter", "pink-haired");
        Assert.IsTrue(f.Pet.SceneEnabled);
        f.Invoke("SetDesktopPetScene", false);
        var saved = LayoutJsonSerializer.Deserialize(JsonSerializer.Serialize(f.Layout)).Layout.DesktopPet;
        Assert.AreEqual("pink-haired", saved.CharacterId);
        Assert.IsFalse(saved.ShowScene);
    }

    [STATestMethod]
    public void PetPicker_AllImportedCardsAreVisible_StagedSelectionDoesNotChangeDesktopUntilApplied()
    {
        using var f = new Fixture();
        f.Enable();
        var picker = new DesktopPetPicker("pixelpaws", false, false);
        using var source = new OffscreenSource(picker);
        VisualTreeHelper.SetRootDpi(picker, new DpiScale(1.5, 1.5));
        picker.Measure(new Size(600, 620));
        picker.Arrange(new Rect(0, 0, 600, 620));
        picker.UpdateLayout();
        CollectionAssert.AreEquivalent(
            DesktopPetCatalog.BuiltInCharacters.Select(character => character.Id).ToArray(),
            picker.Characters.Items.Cast<DesktopPetPicker.Card>().Select(card => card.Id).ToArray());
        foreach (DesktopPetPicker.Card card in picker.Characters.Items)
        {
            Assert.IsNotNull(card.Preview);
            Assert.IsTrue(card.Preview.IsFrozen);
            var item = (ListBoxItem)picker.Characters.ItemContainerGenerator.ContainerFromItem(card);
            Assert.IsTrue(item.ActualHeight > 150);
        }
        picker.Characters.SelectedValue = "pink-haired";
        picker.ShowPet.IsChecked = true;
        picker.ShowScene.IsChecked = true;
        Assert.AreEqual("pixelpaws", f.Layout.DesktopPet.CharacterId, "选择卡片只是预览，尚未应用。");
        bool requested = false;
        picker.ApplyRequested += () => { requested = true; f.Invoke("ApplyDesktopPetSelection", picker.SelectedCharacterId, picker.ShowOnDesktop, picker.SceneSelected); };
        picker.ApplyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.IsTrue(requested);
        Assert.AreEqual("pink-haired", f.Pet.CharacterId);
        Assert.IsTrue(f.Pet.SceneEnabled);
        Assert.IsTrue(f.Layout.DesktopPet.IsVisible);
        var saved = LayoutJsonSerializer.Deserialize(JsonSerializer.Serialize(f.Layout)).Layout;
        Assert.AreEqual("pink-haired", saved.DesktopPet.CharacterId);
        f.Invoke("NormalizeLayout");
        Assert.AreEqual("pink-haired", f.Layout.DesktopPet.CharacterId);
        var reopened = new DesktopPetPicker(saved.DesktopPet.CharacterId, saved.DesktopPet.IsVisible, saved.DesktopPet.ShowScene);
        Assert.AreEqual("pink-haired", reopened.SelectedCharacterId);
        Assert.IsTrue(reopened.ShowOnDesktop && reopened.SceneSelected);
        StringAssert.Contains(picker.SelectedDescription.Text, "粉发伙伴");
        picker.UpdateLayout();
        if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_IMPORTED_QA") == "1")
        {
            string directory = Path.Combine(TestProjectFiles.Root, "artifacts/two-character-actions-v2");
            var image = new RenderTargetBitmap(900, 930, 144, 144, PixelFormats.Pbgra32);
            image.Render(picker);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
            using var output = File.Create(Path.Combine(directory, "picker-preview.png")); encoder.Save(output);
        }
        // A narrow window remains scrollable and keeps its apply controls on screen.
        picker.Measure(new Size(410, 360)); picker.Arrange(new Rect(0, 0, 410, 360)); picker.UpdateLayout();
        Point button = picker.ApplyButton.TranslatePoint(new Point(0, picker.ApplyButton.ActualHeight), picker);
        Assert.IsTrue(button.Y <= 360);
        Assert.IsTrue(picker.Characters.ActualHeight > 60);
        picker.Characters.SelectedIndex = -1;
        Assert.IsTrue(picker.ApplyButton.IsEnabled);
        Assert.IsTrue(picker.PreviewButton.IsEnabled);
        Assert.AreEqual("pink-haired", picker.SelectedCharacterId, "列表清空选择不能丢掉仍在预览的搭配。");
        requested = false;
        picker.ApplyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.IsTrue(requested);
        picker.Characters.SelectedValue = "black-haired";
        Assert.IsTrue(picker.ApplyButton.IsEnabled && picker.PreviewButton.IsEnabled);
    }

    [STATestMethod]
    [DataRow("black-haired")]
    [DataRow("pink-haired")]
    public void ImportedCharacters_RenderRealActionsAndMatchingHitGeometry(string id)
    {
        using var f = new Fixture();
        f.Enable(id);
        f.Invoke("SetDesktopPetScene", true);
        f.Invoke("SetDesktopPetPosition", 300.0, 200.0, true);
        f.Measure(1.5);
        var timer = (DispatcherTimer)typeof(DesktopPetWidget).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Pet)!;
        var preview = new List<(BitmapSource Image, int Milliseconds)>();
        void Capture(int milliseconds)
        {
            Rect bounds = f.Pet.CharacterBounds;
            var frame = f.Pet.CurrentVPetFrame;
            Matrix inverse = f.Pet.CharacterMotionTransform;
            inverse.Invert();
            for (int y = 0; y < 360; y += 5)
            for (int x = 0; x < 360; x += 5)
            {
                Point p = inverse.Transform(new Point(x, y));
                bool inside = p.X >= bounds.Left && p.X < bounds.Right && p.Y >= bounds.Top && p.Y < bounds.Bottom;
                bool opaque = inside && frame.Alpha[(int)((p.Y-bounds.Top)*256/bounds.Height)*256 + (int)((p.X-bounds.Left)*256/bounds.Width)] > 32;
                Assert.AreEqual(opaque, f.Pet.ContainsCharacterPoint(new Point(x, y)));
            }
            f.Window.RootGrid.UpdateLayout();
            var bitmap = new RenderTargetBitmap(1500, 1050, 144, 144, PixelFormats.Pbgra32);
            bitmap.Render(f.Window.RootGrid);
            var crop = new CroppedBitmap(bitmap, new Int32Rect(450, 300, 540, 540));
            Assert.IsTrue(BgraPixels(crop).Where((v, i) => i % 4 == 0).Any(v => v < 80));
            if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_IMPORTED_QA") == "1")
                preview.Add((crop, milliseconds));
        }
        void PlayUntilIdle()
        {
            for (int i = 0; i < 60 && f.Pet.CurrentClip != "idle"; i++)
            { Capture((int)timer.Interval.TotalMilliseconds); f.Pet.AdvanceAnimation(); }
            Assert.AreEqual("idle", f.Pet.CurrentClip);
            Capture(500);
        }
        Capture(600);
        f.Pet.Wave(); PlayUntilIdle();
        f.Pet.ReactToTouch(); PlayUntilIdle();
        if (preview.Count > 0) { SaveFallPreview(preview, id+"-interaction", "artifacts/two-character-actions-v2"); preview.Clear(); }
        f.Pet.SetDragging(true); AdvanceUntil(f.Pet, "raisedLoop"); Capture(400);
        f.Pet.SetDragging(false); PlayUntilIdle();
        if (preview.Count > 0) { SaveFallPreview(preview, id+"-landing", "artifacts/two-character-actions-v2"); preview.Clear(); }
        f.Pet.Rest();
        for (int i = 0; i < 10 && f.Pet.CurrentClip != "sleepLoop"; i++)
        { Capture((int)timer.Interval.TotalMilliseconds); f.Pet.AdvanceAnimation(); }
        Assert.AreEqual("sleepLoop", f.Pet.CurrentClip);
        Capture(1000); f.Pet.WakeUp(); PlayUntilIdle();
        if (preview.Count > 0) SaveFallPreview(preview, id+"-rest", "artifacts/two-character-actions-v2");
    }

    [STATestMethod]
    [DataRow(false, 1.0)]
    [DataRow(true, 1.5)]
    [DataRow(true, 2.0)]
    public void SunsetDuo_UsesAlignedTransparentFrames_WholePairMovesAndStopsWithoutFalling(bool scene, double scale)
    {
        const string id = DesktopPetCatalog.SunsetDuoId;
        using var f = new Fixture();
        f.Enable(id);
        f.Invoke("SetDesktopPetScene", scene);
        f.Invoke("SetDesktopPetPosition", 300.0, 200.0, true);
        f.Measure(scale);
        Assert.AreEqual(360, f.Pet.Width);
        Assert.AreEqual(new Rect(0, 0, 360, 360), f.Pet.CharacterBounds);
        var idle = VPetAnimation.GetClip(id, "idle");
        Assert.AreSame(idle.Frames[0], VPetAnimation.GetClip(id, "touchEnd").Frames[^1]);
        // Blink inserts alter eye color only, while breathing retains its own contour.
        CollectionAssert.AreEqual(idle.Frames[2].Alpha, idle.Frames[3].Alpha);
        CollectionAssert.AreEqual(idle.Frames[8].Alpha, idle.Frames[9].Alpha);
        Assert.IsFalse(BgraPixels(idle.Frames[2].Image).SequenceEqual(BgraPixels(idle.Frames[3].Image)));
        string[] names = ["idle", "wave", "touchStart", "touchLoop", "touchEnd", "raisedStart", "raisedLoop", "raisedEnd", "sleepStart", "sleepLoop", "sleepEnd"];
        foreach (string name in names)
        {
            var clip = VPetAnimation.GetClip(id, name);
            Assert.AreSame(clip, VPetAnimation.GetClip(id, name));
            Assert.AreEqual(clip.Frames.Length, clip.Milliseconds.Length);
            Assert.IsTrue(clip.Milliseconds.All(ms => ms >= 80 && ms <= 1000));
            foreach (var frame in clip.Frames)
            {
                Assert.IsTrue(frame.Image.IsFrozen);
                Assert.AreEqual(512, frame.Image.PixelWidth);
                Assert.AreEqual(512, frame.Image.PixelHeight);
                Assert.IsTrue(frame.Alpha.Count(a => a == 0) > frame.Alpha.Length * .5);
                Assert.IsTrue(frame.Alpha.Count(a => a > 230) > 25000);
                Assert.IsTrue(frame.Alpha.Take(512).All(a => a == 0) && frame.Alpha.TakeLast(512).All(a => a == 0));
                Assert.IsTrue(frame.Alpha.Skip(465 * 512).SequenceEqual(idle.Frames[0].Alpha.Skip(465 * 512)), "脚底在所有动作中保持原位。");
            }
        }
        long generation = f.Field<long>("_layoutSaveGeneration");
        f.Pet.ReactToTouch(); AdvanceUntil(f.Pet, "touchLoop"); AdvanceUntil(f.Pet, "idle");
        f.Pet.SetDragging(true); AdvanceUntil(f.Pet, "raisedLoop");
        for (int i = 0; i < 12; i++) { f.Pet.AdvanceAnimation(); Assert.IsTrue(f.Pet.CharacterMotionTransform.IsIdentity); }
        f.Pet.SetDragging(false);
        Assert.AreEqual("raisedEnd", f.Pet.CurrentClip, "组合停止移动时不能出现单人下落变换。");
        AdvanceUntil(f.Pet, "idle");
        f.Pet.Rest(); AdvanceUntil(f.Pet, "sleepLoop");
        f.Pet.Wave(); Assert.AreEqual("sleepEnd", f.Pet.CurrentClip);
        AdvanceUntil(f.Pet, "wave"); AdvanceUntil(f.Pet, "idle");
        f.Pet.Rest(); AdvanceUntil(f.Pet, "sleepLoop"); f.Pet.WakeUp(); AdvanceUntil(f.Pet, "idle");
        Assert.AreEqual(generation, f.Field<long>("_layoutSaveGeneration"), "动画不能触发布局磁盘保存。");
        for (int y = 0; y < 360; y += 7)
        for (int x = 0; x < 360; x += 7)
        {
            Point point = new(x, y);
            bool character = f.Pet.CurrentVPetFrame.Alpha[(int)(y * 512.0 / 360) * 512 + (int)(x * 512.0 / 360)] > 32;
            bool background = scene && DesktopPetScene.ContainsOpaquePoint(point, new Size(360, 360), id);
            Assert.AreEqual(character, f.Pet.ContainsCharacterPoint(point));
            Assert.AreEqual(character || background, f.Pet.ContainsOpaquePoint(point));
        }
        Assert.IsFalse(f.Pet.ContainsOpaquePoint(new Point(5, 180)), "肖像左右透明区域应穿透鼠标。");
        Assert.AreEqual(scene, f.Pet.ContainsOpaquePoint(new Point(70, 35)), "背景只能在开启时接收拖动。");
        f.Invoke("SetDesktopPetVisible", false);
        Assert.IsFalse(f.Pet.AnimationRunning);
        Assert.IsFalse(f.Pet.ContainsOpaquePoint(new Point(180, 180)));
    }

    [STATestMethod]
    public void SunsetDuo_PickerStagesSelectionAndPersistsOptionalBackground_QuickMenuKeepsLegacyCharacters()
    {
        using var f = new Fixture();
        f.Enable("vpet");
        var picker = new DesktopPetPicker("vpet", true, false);
        picker.Characters.SelectedValue = DesktopPetCatalog.SunsetDuoId;
        Assert.IsTrue(picker.SceneSelected, "首次选择双人组合默认搭配夕阳背景。");
        StringAssert.Contains(picker.ShowScene.ToolTip.ToString()!, "夕阳城楼");
        Assert.AreEqual("vpet", f.Pet.CharacterId);
        picker.ApplyRequested += () => f.Invoke("ApplyDesktopPetSelection", picker.SelectedCharacterId, picker.ShowOnDesktop, picker.SceneSelected);
        picker.ApplyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        f.Invoke("NormalizeLayout");
        var saved = LayoutJsonSerializer.Deserialize(JsonSerializer.Serialize(f.Layout)).Layout.DesktopPet;
        Assert.AreEqual(DesktopPetCatalog.SunsetDuoId, saved.CharacterId);
        Assert.IsTrue(saved.ShowScene && saved.IsVisible);
        var reopened = new DesktopPetPicker(saved.CharacterId, saved.IsVisible, saved.ShowScene);
        Assert.AreEqual(saved.CharacterId, reopened.SelectedCharacterId);
        Assert.IsTrue(reopened.SceneSelected);
        using (var source = new OffscreenSource(reopened))
        {
            reopened.Measure(new Size(600, 620)); reopened.Arrange(new Rect(0, 0, 600, 620)); reopened.UpdateLayout();
            reopened.Characters.ScrollIntoView(reopened.Characters.SelectedItem); reopened.UpdateLayout();
            var card = (ListBoxItem)reopened.Characters.ItemContainerGenerator.ContainerFromItem(reopened.Characters.SelectedItem);
            Assert.IsTrue(card.ActualHeight > 150);
            if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_SUNSET_QA") == "1")
            {
                var image = new RenderTargetBitmap(600, 620, 96, 96, PixelFormats.Pbgra32); image.Render(reopened);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
                string path = Path.Combine(TestProjectFiles.Root, "artifacts/sunset-duo-actions-v2/picker-preview.png");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var output = File.Create(path); encoder.Save(output);
            }
        }
        picker.ShowScene.IsChecked = false;
        picker.ApplyButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.IsFalse(f.Pet.SceneEnabled);
        var withoutScene = new DesktopPetPicker(f.Pet.CharacterId, true, false);
        Assert.IsFalse(withoutScene.SceneSelected, "重新打开选择器要保留用户关闭背景的决定。");
        f.Invoke("SetDesktopPetCharacter", "vpet");
        Assert.AreEqual(168, f.Pet.Width);
        Assert.AreSame(DesktopPetScene.Background, DesktopPetScene.BackgroundFor("vpet"));
        f.Invoke("SetDesktopPetCharacter", DesktopPetCatalog.SunsetDuoId);
        Assert.IsTrue(f.Pet.SceneEnabled);
        var menu = f.Pet.ContextMenu;
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.IsTrue(CharacterChoices(menu).Single(i => Equals(i.Tag, DesktopPetCatalog.SunsetDuoId)).IsChecked);
        Assert.AreEqual("夕阳城楼", SceneChoice(menu).Header);
        f.Invoke("SetDesktopPetCharacter", "pink-haired");
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.AreEqual("透明夕阳城楼", SceneChoice(menu).Header);
    }

    [STATestMethod]
    public void SunsetDuo_ActualControlRendersBackgroundAndExportsTimedAnimation()
    {
        using var f = new Fixture();
        f.Enable(DesktopPetCatalog.SunsetDuoId);
        f.Invoke("SetDesktopPetScene", true);
        f.Invoke("SetDesktopPetPosition", 300.0, 200.0, true);
        f.Measure(1.5);
        var timer = (DispatcherTimer)typeof(DesktopPetWidget).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Pet)!;
        bool export = Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_SUNSET_QA") == "1";
        var preview = new List<(BitmapSource Image, int Milliseconds)>();
        BitmapSource Capture(int milliseconds)
        {
            f.Window.RootGrid.UpdateLayout();
            var image = new RenderTargetBitmap(1500, 1050, 144, 144, PixelFormats.Pbgra32);
            image.Render(f.Window.RootGrid);
            var crop = new CroppedBitmap(image, new Int32Rect(450, 300, 540, 540));
            if (export) preview.Add((crop, milliseconds));
            return crop;
        }
        byte[] first = BgraPixels(Capture((int)timer.Interval.TotalMilliseconds));
        for (int i = 1; i < VPetAnimation.GetClip(DesktopPetCatalog.SunsetDuoId, "idle").Frames.Length; i++)
        { f.Pet.AdvanceAnimation(); Capture((int)timer.Interval.TotalMilliseconds); }
        f.Pet.Wave();
        for (int i = 0; i < 30 && f.Pet.CurrentClip != "idle"; i++)
        { Capture((int)timer.Interval.TotalMilliseconds); f.Pet.AdvanceAnimation(); }
        Assert.AreEqual("idle", f.Pet.CurrentClip);
        if (export) { SaveFallPreview(preview, "desktop-idle-and-greeting", "artifacts/sunset-duo-actions-v2"); preview.Clear(); }
        f.Pet.Rest();
        AdvanceUntil(f.Pet, "sleepLoop");
        byte[] resting = BgraPixels(Capture((int)timer.Interval.TotalMilliseconds));
        Assert.IsFalse(first.SequenceEqual(resting), "真实控件必须呈现闭眼变化。");
        // Bottom shoes and the sunset sky are static even when the expression changes.
        Assert.IsTrue(first.Skip(500 * 540 * 4).SequenceEqual(resting.Skip(500 * 540 * 4)));
        for (int i = 1; i < 8; i++) { f.Pet.AdvanceAnimation(); Capture((int)timer.Interval.TotalMilliseconds); }
        f.Pet.WakeUp();
        for (int i = 0; i < 30 && f.Pet.CurrentClip != "idle"; i++)
        { Capture((int)timer.Interval.TotalMilliseconds); f.Pet.AdvanceAnimation(); }
        Assert.AreEqual("idle", f.Pet.CurrentClip);
        Capture(500);
        if (export) SaveFallPreview(preview, "desktop-rest-and-wake", "artifacts/sunset-duo-actions-v2");
        f.Invoke("SetDesktopPetScene", false); f.Measure(1.5);
        Assert.IsFalse(first.SequenceEqual(BgraPixels(Capture(300))), "关闭背景应实际改变绘制结果。");
    }

    [STATestMethod]
    public void SunsetDuo_AmbientActionsCycleBeforeRest_AndHiddenOrDraggedPetsDoNotReact()
    {
        using var f = new Fixture(); f.Enable(DesktopPetCatalog.SunsetDuoId);
        long generation = f.Field<long>("_layoutSaveGeneration");
        foreach (string next in new[] { "wave", "look", "sway", "sleepStart" })
        {
            AdvanceUntil(f.Pet, next, 50);
            if (next != "sleepStart") AdvanceUntil(f.Pet, "idle");
        }
        AdvanceUntil(f.Pet, "sleepLoop");
        AdvanceUntil(f.Pet, "idle", 30);
        f.Pet.Rest(); AdvanceUntil(f.Pet, "sleepLoop");
        for (int i = 0; i < 24; i++) f.Pet.AdvanceAnimation();
        Assert.AreEqual("sleepLoop", f.Pet.CurrentClip, "手动休息应持续，自动依偎才会自行结束。");
        f.Pet.SwayHands(); Assert.AreEqual("sleepEnd", f.Pet.CurrentClip);
        AdvanceUntil(f.Pet, "sway"); AdvanceUntil(f.Pet, "idle");
        f.Pet.SetDragging(true); f.Pet.LookAtPartner(); f.Pet.SwayHands();
        Assert.AreEqual("raisedStart", f.Pet.CurrentClip);
        f.Pet.SetDragging(false); AdvanceUntil(f.Pet, "idle");
        Assert.AreEqual(generation, f.Field<long>("_layoutSaveGeneration"));
        f.Invoke("SetDesktopPetVisible", false); f.Pet.LookAtPartner(); f.Pet.SwayHands();
        Assert.AreEqual("idle", f.Pet.CurrentClip); Assert.IsFalse(f.Pet.AnimationRunning);
        f.Enable("pink-haired"); f.Pet.LookAtPartner(); f.Pet.SwayHands();
        Assert.AreEqual("idle", f.Pet.CurrentClip, "组合专用动作不能套用到其他角色。");
        var menu = f.Pet.ContextMenu;
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        var duoActions = SubmenuCommands(menu, "互动动作").Where(i => Equals(i.Tag, "duo-action")).ToArray();
        Assert.HasCount(2, duoActions);
        Assert.IsTrue(duoActions.All(i => i.Visibility == Visibility.Collapsed));
    }

    [STATestMethod]
    [DataRow("look")]
    [DataRow("sway")]
    public void SunsetDuo_AddedActionsChangeUpperBody_KeepFeetAndHitGeometry(string action)
    {
        using var f = new Fixture(); f.Enable(DesktopPetCatalog.SunsetDuoId);
        f.Invoke("SetDesktopPetScene", true); f.Invoke("SetDesktopPetPosition", 300.0, 200.0, true); f.Measure(1.5);
        byte[] original = BgraPixels(f.Pet.CurrentVPetFrame.Image);
        var timer = (DispatcherTimer)typeof(DesktopPetWidget).GetField("_timer", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f.Pet)!;
        if (action == "look") f.Pet.LookAtPartner(); else f.Pet.SwayHands();
        Assert.AreEqual(action, f.Pet.CurrentClip);
        int largestChange = 0;
        var preview = new List<(BitmapSource Image, int Milliseconds)>();
        for (int step = 0; step < 30 && f.Pet.CurrentClip != "idle"; step++)
        {
            var frame = f.Pet.CurrentVPetFrame; byte[] current = BgraPixels(frame.Image);
            int changed = 0;
            for (int i = 0; i < current.Length; i += 4)
                if (Math.Abs(current[i] - original[i]) + Math.Abs(current[i+1] - original[i+1]) + Math.Abs(current[i+2] - original[i+2]) > 45) changed++;
            largestChange = Math.Max(largestChange, changed);
            Assert.IsTrue(original.Skip(465*512*4).SequenceEqual(current.Skip(465*512*4)), "肢体动作不得改动原脚底像素。");
            for (int y = 0; y < 360; y += 7)
            for (int x = 0; x < 360; x += 7)
                Assert.AreEqual(frame.Alpha[(int)(y*512.0/360)*512+(int)(x*512.0/360)] > 32, f.Pet.ContainsCharacterPoint(new Point(x,y)));
            if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_SUNSET_QA") == "1")
            {
                f.Window.RootGrid.UpdateLayout();
                var image = new RenderTargetBitmap(1500, 1050, 144, 144, PixelFormats.Pbgra32); image.Render(f.Window.RootGrid);
                preview.Add((new CroppedBitmap(image,new Int32Rect(450,300,540,540)),(int)timer.Interval.TotalMilliseconds));
            }
            f.Pet.AdvanceAnimation();
        }
        Assert.AreEqual("idle", f.Pet.CurrentClip);
        Assert.IsTrue(largestChange > 1000, "新动作必须带来明显肢体或朝向变化，不能只是原有眨眼微动。");
        if (preview.Count > 0) SaveFallPreview(preview,"desktop-"+action,"artifacts/sunset-duo-actions-v2");
    }

    [STATestMethod]
    public void MaterialComposition_AppliesAndReloadsIndependentSceneAndPosition()
    {
        using var f = new Fixture();
        f.Enable("black-haired");
        var picker = new DesktopPetPicker("black-haired", true, true);
        picker.Scenes.SelectedValue = "tiananmen";
        picker.CharacterScale.Value = .75;
        picker.CharacterX.Value = -90;
        picker.CharacterY.Value = 12;
        picker.CopyCompositionTo(f.Layout.DesktopPet);
        f.Invoke("ApplyDesktopPetSelection", "black-haired", true, true);
        f.Measure(1.5);
        Assert.AreEqual("tiananmen", f.Pet.SceneId);
        Rect expected = f.Pet.CharacterBounds;
        Assert.IsTrue(expected.Width < 168 && expected.Left < 168);
        f.Invoke("InitializeDesktopPet"); f.Measure(1.5);
        Assert.AreEqual(expected, f.Pet.CharacterBounds);
        f.Invoke("SetDesktopPetCharacter", "pink-haired"); f.Measure(1.5);
        Assert.AreEqual("tiananmen", f.Pet.SceneId);
        Assert.AreEqual(expected, f.Pet.CharacterBounds);
        var saved = LayoutJsonSerializer.Deserialize(JsonSerializer.Serialize(f.Layout)).Layout;
        Assert.AreEqual(-90, saved.DesktopPet.CharacterShiftX);
        Assert.AreEqual(.75, saved.DesktopPet.CharacterScale);
    }

    private static void AdvanceUntil(DesktopPetWidget pet, string clip, int maximumFrames = 100)
    {
        for (int frame = 0; frame < maximumFrames && pet.CurrentClip != clip; frame++) pet.AdvanceAnimation();
        Assert.AreEqual(clip, pet.CurrentClip, "动作应在有限帧内完成转换。");
    }

    private static DesktopMonitorRegion Monitor(string name, Rect area, bool primary) => new()
    { DeviceName = name, Bounds = area, WorkArea = area, IsPrimary = primary };

    [STATestMethod]
    public void PersonalNames_UpdateAccessibilityAndQuickMenuWithoutShowingToolTipOrChangingComposition()
    {
        using var f = new Fixture();
        f.Enable("vpet");
        var library = DesktopPetLibrary.Shared;
        var names = library.ReadSnapshot().DisplayNames;
        string before = JsonSerializer.Serialize(f.Layout.DesktopPet);
        try
        {
            library.SetDisplayName("vpet", "小萝");
            library.SetDisplayName(f.Pet.SceneId, "小院子");
            f.Invoke("UpdateDesktopPetDescription");
            f.Pet.ContextMenu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            Assert.IsNull(f.Pet.ToolTip);
            Assert.AreEqual("桌面宠物 · 小萝", System.Windows.Automation.AutomationProperties.GetName(f.Pet));
            Assert.AreEqual("小萝", CharacterChoices(f.Pet.ContextMenu).Single(i => Equals(i.Tag, "vpet")).Header);
            Assert.AreEqual("小院子", SceneChoice(f.Pet.ContextMenu).Header);
            Assert.AreEqual(before, JsonSerializer.Serialize(f.Layout.DesktopPet));
        }
        finally
        {
            library.SetDisplayName("vpet", names.GetValueOrDefault("vpet"));
            library.SetDisplayName(f.Pet.SceneId, names.GetValueOrDefault(f.Pet.SceneId));
        }
    }

    internal static IEnumerable<MenuItem> SubmenuCommands(ContextMenu menu, string header) =>
        menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, header)).Items.OfType<MenuItem>();

    private static IEnumerable<MenuItem> CharacterChoices(ContextMenu menu) =>
        SubmenuCommands(menu, "角色与场景").Where(i => !Equals(i.Tag, "scene"));

    private static MenuItem SceneChoice(ContextMenu menu) =>
        SubmenuCommands(menu, "角色与场景").Single(i => Equals(i.Tag, "scene"));

    internal sealed class Fixture : IDisposable
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        public MainWindow Window { get; }
        public DesktopPetWidget Pet => Window.DesktopPet;
        public AppLayoutData Layout => Field<AppLayoutData>("_appLayout");
        public DesktopGeometry Geometry { get; } = new([Monitor("PRIMARY", new Rect(0, 0, 1000, 700), true)]);
        private readonly OffscreenSource _source;

        public Fixture(TimeProvider? clock = null)
        {
            Window = new(false, _ => { }, focusTimeProvider: clock);
            Window.Content = null;
            Window.ControlPanel.Visibility = Visibility.Collapsed;
            Window.ControlPanelRestoreButton.Visibility = Visibility.Collapsed;
            Window.RecycleBinWidget.Visibility = Visibility.Collapsed;
            Window.RootGrid.Background = new SolidColorBrush(Color.FromRgb(178, 211, 215));
            _source = new OffscreenSource(Window.RootGrid);
            Set("_desktopGeometry", Geometry);
        }

        public void Enable(string character = "pixelpaws")
        {
            Layout.DesktopPet.CharacterId = character;
            Layout.DesktopPet.IsVisible = true;
            Invoke("InitializeDesktopPet");
            Measure(1);
        }

        public T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, Private)!.GetValue(Window)!;
        public void Set(string name, object value) => typeof(MainWindow).GetField(name, Private)!.SetValue(Window, value);
        public object? Invoke(string name, params object[] args) => typeof(MainWindow).GetMethod(name, Private)!.Invoke(Window, args);
        public bool Hit(double x, double y) => (bool)Invoke("IsInteractiveClientPoint", new Point(x, y))!;

        public void BeginFakeDrag(Point start, Point preview)
        {
            Invoke("SetDesktopPetPosition", start.X, start.Y, true);
            Set("_isDesktopPetDragging", true);
            Set("_desktopPetDragMoved", true);
            Set("_desktopPetDragStartPosition", start);
            Pet.SetDragging(true);
            Invoke("SetDesktopPetPosition", preview.X, preview.Y, false);
        }

        public void Measure(double scale)
        {
            VisualTreeHelper.SetRootDpi(Window.RootGrid, new DpiScale(scale, scale));
            Window.RootGrid.Measure(new Size(1000, 700));
            Window.RootGrid.Arrange(new Rect(0, 0, 1000, 700));
            Window.RootGrid.UpdateLayout();
        }

        public void Render(string name, double scale)
        {
            Window.RootGrid.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)(1000 * scale), (int)(700 * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(Window.RootGrid);
            var pixel = new byte[4];
            bitmap.CopyPixels(new Int32Rect((int)(556 * scale), (int)(340 * scale), 1, 1), pixel, 4, 0);
            Assert.IsTrue(pixel[0] < 150, "打包的真实猫图应绘制到桌面上，不能只是空控件。");
            if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_PET_QA") != "1") return;
            string directory = Path.Combine(TestProjectFiles.Root, "artifacts/desktop-pet");
            Directory.CreateDirectory(directory);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(directory, name));
            encoder.Save(stream);
        }

        public void RenderVPet(double scale)
        {
            Window.RootGrid.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)(1000 * scale), (int)(700 * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(Window.RootGrid);
            var crop = new CroppedBitmap(bitmap, new Int32Rect((int)(300 * scale), (int)(200 * scale),
                (int)(168 * scale), (int)(168 * scale)));
            var pixels = new byte[crop.PixelWidth * crop.PixelHeight * 4];
            crop.CopyPixels(pixels, crop.PixelWidth * 4, 0);
            Assert.IsTrue(pixels.Where((value, index) => index % 4 == 0).Any(value => value < 80), "真实角色应绘制出深色轮廓。");
            if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_PET_QA") != "1") return;
            string directory = Path.Combine(TestProjectFiles.Root, "artifacts/vpet-adaptation/render");
            Directory.CreateDirectory(directory);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(crop));
            using var stream = File.Create(Path.Combine(directory, $"vpet-{Pet.CurrentClip}-{scale}.png"));
            encoder.Save(stream);
        }

        public void RenderScene(double scale)
        {
            Brush background = Window.RootGrid.Background;
            Window.RootGrid.Background = null;
            Window.RootGrid.UpdateLayout();
            var desktop = new RenderTargetBitmap((int)(1000 * scale), (int)(700 * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            desktop.Render(Window.RootGrid);
            Window.RootGrid.Background = background;
            var bitmap = new CroppedBitmap(desktop, new Int32Rect((int)(Pet.Margin.Left * scale), (int)(Pet.Margin.Top * scale),
                (int)(360 * scale), (int)(360 * scale)));
            var pixel = new byte[4];
            bitmap.CopyPixels(new Int32Rect((int)(120 * scale), (int)(150 * scale), 1, 1), pixel, 4, 0);
            Assert.IsTrue(pixel[1] > pixel[0] && pixel[1] > pixel[2] && pixel[3] == 255,
                "打包的树冠应绘制为不透明绿色，不能仅通过命中检查。");
            bitmap.CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
            Assert.AreEqual(0, pixel[3]);
            bitmap.CopyPixels(new Int32Rect((int)(175 * scale), (int)(316 * scale), 1, 1), pixel, 4, 0);
            Assert.IsTrue(pixel[2] > pixel[1], "前景粉色小花必须显示在草地上。");
            if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_PET_QA") != "1") return;
            string directory = Path.Combine(TestProjectFiles.Root, "artifacts/scene-integration/render");
            Directory.CreateDirectory(directory);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(directory, $"{Pet.CharacterId}-{Pet.CurrentClip}-{scale}.png"));
            encoder.Save(stream);
        }

        public void Dispose()
        {
            Set("_isClosing", true);
            Invoke("UpdateDesktopPetVisibility");
            Field<DispatcherTimer>("_layoutSaveTimer").Stop();
            Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            _source.Dispose();
        }
    }

    private sealed class OffscreenSource : PresentationSource, IDisposable
    {
        private readonly Visual _root;
        private bool _disposed;
        public OffscreenSource(Visual root) { _root = root; AddSource(); RootChanged(null, root); }
        public override Visual RootVisual { get => _root; set => throw new NotSupportedException(); }
        public override bool IsDisposed => _disposed;
        protected override CompositionTarget GetCompositionTargetCore() => null!;
        public void Dispose() { RootChanged(_root, null); RemoveSource(); _disposed = true; }
    }
}

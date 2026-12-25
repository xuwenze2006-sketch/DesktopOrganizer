using System.Windows;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PetGestureSessionTests
{
    private const string Partner = DesktopPetCatalog.RealtimePartnerId;
    private const string Duo = DesktopPetCatalog.SunsetDuoId;

    [TestMethod]
    [DataRow("挥挥手！", "wave")]
    [DataRow("可以向我挥挥手吗？", "wave")]
    [DataRow(" 请你挥个手吧。 ", "wave")]
    [DataRow("摸摸头", "touch")]
    [DataRow("让我摸摸头吧", "touch")]
    [DataRow("休息一下", "rest")]
    [DataRow("醒醒", "wake")]
    [DataRow("停止动作", "stop")]
    public void RespondsToWholeRequestsInTheCurrentVoice(string input, string motion)
    {
        var answers = new HashSet<string>();
        foreach (var mood in Enum.GetValues<PetTemperament>())
        {
            var session = new PetGestureSession();
            Assert.IsTrue(session.TryRespond(input, new(mood, ""), Partner, out var reply));
            Assert.AreEqual(motion, reply.Motion);
            Assert.IsTrue(answers.Add(reply.Text));
            Assert.IsFalse(reply.OffersHighFive);
        }
    }

    [TestMethod]
    [DataRow("你好")]
    [DataRow("晚安")]
    [DataRow("猜拳")]
    [DataRow("击掌")]
    [DataRow("不想摸摸头")]
    [DataRow("不要挥挥手")]
    [DataRow("别停一下")]
    [DataRow("我想休息一下")]
    [DataRow("帮我安排休息一下")]
    [DataRow("请记住，休息一下再学习")]
    [DataRow("挥挥手是什么意思？")]
    [DataRow("把挥手换成别的动作")]
    [DataRow("我明早七点要醒醒脑")]
    [DataRow("今晚八点到九点，练习挥手")]
    public void ChatGamesPlansAndNegationsDoNotBecomeGestures(string input)
    {
        var session = new PetGestureSession();
        Play(session, "挥手");
        Assert.IsFalse(session.TryRespond(input, PetPersonality.Default, Partner, out _));
        Assert.IsFalse(session.TryRespond("再来一次", PetPersonality.Default, Partner, out _));
    }

    [TestMethod]
    public void FollowsOnlyRecentSameCharacterActionsAndStopsWithoutReplaying()
    {
        var clock = new ManualFocusTimeProvider();
        var session = new PetGestureSession(clock);
        foreach (var prompt in new[] { "再来一次", "换一个", "停一下" })
            Assert.IsFalse(session.TryRespond(prompt, PetPersonality.Default, Partner, out _));
        var wave = Play(session, "挥手");
        clock.Advance(TimeSpan.FromSeconds(59));
        var again = Play(session, "再来一次");
        Assert.AreEqual(wave.Motion, again.Motion);
        Assert.AreNotEqual(wave.Text, again.Text);
        Assert.AreNotEqual(wave.Motion, Play(session, "换一个").Motion);
        Assert.AreEqual("stop", Play(session, "停一下").Motion);
        Assert.IsFalse(session.TryRespond("再来一次", PetPersonality.Default, Partner, out _));
        Play(session, "挥手");
        clock.Advance(TimeSpan.FromSeconds(61));
        Assert.IsFalse(session.TryRespond("再来一次", PetPersonality.Default, Partner, out _));
        Play(session, "挥手");
        Assert.IsFalse(session.TryRespond("换一个", PetPersonality.Default, Duo, out _));
        Assert.IsFalse(session.TryRespond("再来一次", PetPersonality.Default, Partner, out _));
        Play(session, "摸摸头");
        session.Reset();
        Assert.IsFalse(session.TryRespond("再来一次", PetPersonality.Default, Partner, out _));
    }

    [TestMethod]
    public void OfflineFollowUpsExpireAndNeverCarryAcrossTopicsOrPersonalities()
    {
        var clock = new ManualFocusTimeProvider();
        var session = new PetOfflineConversation(clock);
        var persona = PetPersonality.Default;
        string? Say(string input) => session.Reply(input, persona)?.Text;
        Assert.AreEqual(persona.Encourage(), Say("我卡住了"));
        Assert.AreEqual(persona.SmallerStep(), Say("还是不会"));
        Assert.AreEqual(persona.Breakthrough(), Say("我做出来了！"));
        Assert.AreEqual(persona.Recall(), Say("然后呢？"));
        Assert.IsNull(Say("然后呢"));
        Say("有点累");
        Assert.AreEqual(persona.Refreshed(), Say("我好多了"));
        Say("有点累");
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.IsNull(Say("我好多了"));
        Say("这题好难");
        Assert.IsNull(Say("我没说我学会了"));
        Assert.AreEqual(persona.Celebrate(), Say("我做到了"));
        Say("我卡住了");
        Assert.IsNull(session.Reply("还是不会", new(PetTemperament.Playful, "")));
    }

    [STATestMethod]
    public void OfflineChatFollowsAStruggleAcrossViewsAndLeavesThePlanAlone()
    {
        using var fixture = new StudyPetChatTests.ChatFixture();
        fixture.Window.SetBubbleMode(true);
        fixture.Send("我卡住了");
        fixture.Window.SetBubbleMode(false);
        fixture.Send("我做出来了");
        Assert.AreEqual(PetPersonality.Default.Breakthrough(), fixture.LastBubble);
        fixture.Send("然后呢");
        Assert.AreEqual("think", fixture.Reactions.Last());
        fixture.Send("这题好难");
        fixture.Send("挥手");
        fixture.Send("我学会了");
        Assert.AreEqual(PetPersonality.Default.Celebrate(), fixture.LastBubble);
        Assert.IsNull(fixture.Study.Draft);
        Assert.IsEmpty(fixture.Handler.Requests);
    }

    [TestMethod]
    public void PartnerActionsAreOnlyOfferedToThePair()
    {
        var session = new PetGestureSession();
        Assert.IsFalse(session.TryRespond("牵手轻摆", PetPersonality.Default, Partner, out _));
        Assert.IsFalse(session.TryRespond("相视一笑", PetPersonality.Default, Partner, out _));
        Assert.AreEqual("touch", Play(session, "相视一笑", Duo).Motion);
        Assert.AreEqual("sway", Play(session, "换一个", Duo).Motion);
        Assert.AreEqual("sway", Play(session, "牵手轻摆", Duo).Motion);
    }

    [STATestMethod]
    public void BothChatSizesShareLocalActionsButKeepThePlannerAndGamesIndependent()
    {
        using var fixture = new StudyPetChatTests.ChatFixture();
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        fixture.Handler.PlanReplies.Enqueue("""{"question":"几点结束晚饭？"}""");
        fixture.Send("帮我安排晚饭后的英语");
        var question = fixture.Study.PendingQuestion;
        Assert.IsNotNull(question);
        fixture.Window.SetBubbleMode(true);
        fixture.Send("挥挥手");
        Assert.AreEqual(fixture.LastBubble, fixture.Window.CompactReply.Text);
        fixture.Window.SetBubbleMode(false);
        fixture.Send("再来一次");
        Assert.AreEqual("wave", fixture.Reactions.Last());
        Assert.IsEmpty(fixture.Window.MessageBoxInput.Text);
        Assert.HasCount(1, fixture.Handler.Requests);
        Assert.AreEqual(question, fixture.Study.PendingQuestion);
        fixture.Send("七点半");
        Assert.IsNotNull(fixture.Study.Draft);
        Assert.AreEqual(2, fixture.Handler.PlanRequests);
        fixture.Window.MessageBoxInput.Text = "挥挥手";
        StudyPetChatTests.ChatFixture.Wait(fixture.Window.SubmitAsync(PetMessageKind.Remember));
        StringAssert.Contains(fixture.Window.PreferenceText.Text, "挥挥手");
        fixture.Send("摸头");
        Assert.AreEqual(Visibility.Visible, fixture.Window.PreferenceCard.Visibility);
        fixture.Send("猜拳");
        fixture.Send("剪刀");
        StringAssert.Contains(fixture.LastBubble, "你出剪刀");
        Assert.HasCount(2, fixture.Handler.Requests);
        Assert.IsNull(fixture.Focus.Active);
    }

    [STATestMethod]
    public void HostResolvesTheCurrentPetAndDoesNotClaimUnavailableActions()
    {
        using var f = new DesktopPetTests.Fixture();
        f.Enable(Duo);
        f.Set("_isAttachedToDesktop", true);
        var shown = new List<StudyPetChatWindow>();
        f.Window.PresentPetChat = shown.Add;
        f.Invoke("OpenPetChat", false, "");
        var chat = shown.Single();
        void Send(string input)
        {
            chat.MessageBoxInput.Text = input;
            StudyPetChatTests.ChatFixture.Wait(chat.SubmitAsync());
        }
        try
        {
            Send("牵手轻摆");
            Assert.AreEqual("sway", f.Pet.CurrentClip);
            Send("停一下");
            Assert.AreEqual("idle", f.Pet.CurrentClip);
            f.Invoke("SetDesktopPetCharacter", "pixelpaws");
            Send("挥手");
            Assert.AreEqual("wave", f.Pet.CurrentClip);
            Send("停一下");
            Assert.AreEqual("idle", f.Pet.CurrentClip);
            f.Invoke("SetDesktopPetVisible", false);
            Send("休息一下");
            Assert.AreEqual("idle", f.Pet.CurrentClip);
            StringAssert.Contains(chat.CompactReply.Text, "显示");
            f.Invoke("SetDesktopPetVisible", true);
            Send("再来一次");
            Assert.AreEqual("idle", f.Pet.CurrentClip);
        }
        finally { chat.Close(); f.Window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow("pixelpaws", "wave")]
    [DataRow("black-haired", "wave")]
    [DataRow(Partner, "wave")]
    [DataRow("vpet", "touchStart")]
    public void AnExplicitReplayFinishesTheCurrentMotionAndAddsAtMostOneMore(string id, string firstClip)
    {
        using var f = new DesktopPetTests.Fixture();
        f.Enable(id);
        var pet = f.Pet;
        var session = new PetGestureSession();
        void Send(string command) =>
            Assert.IsTrue(PetGestureSession.Perform(pet, Play(session, command, id).Motion, session.IsReplay));
        Send("挥手");
        Assert.AreEqual(firstClip, pet.CurrentClip);
        pet.AdvanceAnimation();
        var frame = pet.CurrentFrame;
        Send("再来一次");
        Send("再来一次");
        Assert.AreEqual(frame, pet.CurrentFrame);
        Assert.IsTrue(session.IsReplay);
        int restarts = 0;
        for (int i = 0; i < 200 && pet.CurrentClip != "idle"; i++)
        {
            pet.AdvanceAnimation();
            if (pet.CurrentClip == firstClip && pet.CurrentFrame == 0) restarts++;
        }
        Assert.AreEqual("idle", pet.CurrentClip);
        Assert.AreEqual(id == "pixelpaws" ? 3 : 1, restarts, "小黑猫的挥手片段本身以第 0 帧开始和结束。");
    }

    [STATestMethod]
    public void StoppingClearsQueuedMotionsAndPreservesStudyAndExistingGestures()
    {
        using var f = new DesktopPetTests.Fixture();
        f.Enable(Partner);
        var pet = f.Pet;
        pet.AnimateCompanion = false;
        pet.SetStudyPose(FocusCountdownState.Paused, false);
        Assert.IsTrue(PetGestureSession.Perform(pet, "wave"));
        Assert.IsTrue(PetGestureSession.Perform(pet, "touch"));
        Assert.IsTrue(PetGestureSession.Perform(pet, "stop"));
        for (int i = 0; i < 40; i++) pet.AdvanceAnimation();
        Assert.AreEqual("readPaused", pet.CurrentClip);
        Assert.IsFalse(PetGestureSession.Perform(pet, "sway"));
        Assert.IsFalse(PetGestureSession.Perform(pet, "anything"));
        Assert.IsTrue(pet.BeginHighFive(PetTemperament.Gentle));
        Assert.IsFalse(PetGestureSession.Perform(pet, "wave"));
        Assert.IsTrue(pet.IsAwaitingHighFive);
        pet.SetDragging(true);
        Assert.IsFalse(PetGestureSession.Perform(pet, "stop"));
        Assert.AreEqual("raisedStart", pet.CurrentClip);
        pet.SetDragging(false);
        Assert.IsFalse(PetGestureSession.Perform(pet, "rest"));
        Assert.AreEqual("fall", pet.CurrentClip);
    }

    private static PetPlayReply Play(PetGestureSession session, string input, string id = Partner)
    {
        Assert.IsTrue(session.TryRespond(input, PetPersonality.Default, id, out var reply), input);
        return reply;
    }
}

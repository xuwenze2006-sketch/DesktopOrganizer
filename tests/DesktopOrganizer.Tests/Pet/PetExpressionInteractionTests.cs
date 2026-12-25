using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PetExpressionInteractionTests
{
    [STATestMethod]
    public void OnlineConversationRespectsTheModelsChoiceToSpeakQuietlyOrOfferEncouragement()
    {
        using var chat = new StudyPetChatTests.ChatFixture();
        chat.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        chat.Send("今天有点累。");
        Assert.AreEqual("reply", chat.Reactions.Single());
        chat.Handler.PlanReplies.Enqueue("""
            {"windows":[{"startMinute":480,"endMinute":510}],
             "segments":[{"title":"英语","windowIndex":0,"minutes":25,"isBreak":false}],
             "unscheduled":[],"cue":"encourage"}
            """);
        chat.Send("现在有30分钟，学英语");
        Assert.IsNotNull(chat.Study.Draft);
        Assert.IsEmpty(chat.Study.Current.Blocks);
        CollectionAssert.AreEqual(new[] { "reply", "encourage" }, chat.Reactions);
        Assert.HasCount(2, chat.Handler.Requests);
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void RepliesReachTheCharacterFromBothChatSurfaces(bool compact)
    {
        using var fixture = new DesktopPetTests.Fixture(new ManualFocusTimeProvider());
        fixture.Enable(DesktopPetCatalog.RealtimePartnerId);
        fixture.Set("_isAttachedToDesktop", true);
        var opened = new List<StudyPetChatWindow>();
        fixture.Window.PresentPetChat = opened.Add;
        fixture.Invoke("OpenPetChat", compact, "");
        var chat = opened.Single();
        try
        {
            Send("今天有点累。");
            Assert.AreEqual(("listen", 1L), Expression(fixture.Pet));
            Send("这题好难！");
            Assert.AreEqual(("encourage", 2L), Expression(fixture.Pet));
            Send("我学会了！");
            Assert.AreEqual(("celebrate", 3L), Expression(fixture.Pet));
            Send("下一项是什么？");
            Send("我没说我学会了");
            Assert.AreEqual(3L, Expression(fixture.Pet).Sequence);
        }
        finally
        {
            chat.Close();
            fixture.Window.DisposeFocusCountdown();
        }

        void Send(string message)
        {
            chat.MessageBoxInput.Text = message;
            StudyPetChatTests.ChatFixture.Wait(chat.SubmitAsync());
        }
    }

    [STATestMethod]
    public void TimerPausesAndFinishesOnceAndCompletingABreakDoesNotCelebrate()
    {
        var clock = new ManualFocusTimeProvider();
        using var fixture = new DesktopPetTests.Fixture(clock);
        var window = fixture.Window;
        var pet = fixture.Pet;
        pet.AnimateCompanion = false;
        fixture.Enable(DesktopPetCatalog.RealtimePartnerId);
        try
        {
            Click(window.Focus25Button);
            Assert.AreEqual("readLoop", pet.CurrentClip);
            Click(window.FocusPauseButton);
            Assert.AreEqual(("listen", 1L), Expression(pet));
            window.RefreshFocusCountdown();
            Assert.AreEqual(1L, Expression(pet).Sequence);
            Click(window.FocusPauseButton);
            clock.Advance(TimeSpan.FromMinutes(25));
            window.RefreshFocusCountdown();
            Assert.AreEqual(("celebrate", 2L), Expression(pet));
            window.RefreshFocusCountdown();
            Click(window.FocusNextBreakButton);
            Assert.IsTrue(fixture.Field<FocusCountdown>("_focusCountdown").IsBreak);
            clock.Advance(TimeSpan.FromMinutes(5));
            window.RefreshFocusCountdown();
            Assert.AreEqual(FocusCountdownState.Completed, fixture.Field<FocusCountdown>("_focusCountdown").State);
            Assert.AreEqual(2L, Expression(pet).Sequence);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void OfferedPalmHasPriorityOverBothAChatReactionAndATimerCompletion()
    {
        using var fixture = new DesktopPetTests.Fixture();
        fixture.Enable(DesktopPetCatalog.RealtimePartnerId);
        var pet = fixture.Pet;
        pet.AnimateCompanion = false;
        pet.SetStudyPose(FocusCountdownState.Running, false);
        Assert.IsTrue(pet.BeginHighFive(PetTemperament.Gentle));
        fixture.Invoke("ReactToStudyEvent", "encourage");
        pet.SetStudyPose(FocusCountdownState.Completed, false);
        Assert.IsTrue(pet.IsAwaitingHighFive);
        Assert.AreEqual("highFiveHold", pet.CurrentClip);
        Assert.AreEqual(0L, Expression(pet).Sequence);
    }

    [STATestMethod]
    public void FastChatRepliesDuringPettingPlayOnlyTheLatestAfterTheHandWithdraws()
    {
        using var fixture = new DesktopPetTests.Fixture();
        fixture.Enable(DesktopPetCatalog.RealtimePartnerId);
        var pet = fixture.Pet;
        pet.ReactToTouch();
        Assert.AreEqual("touchStart", pet.CurrentClip);
        fixture.Invoke("ReactToStudyEvent", "listen");
        fixture.Invoke("ReactToStudyEvent", "encourage");
        Assert.AreEqual(0L, Expression(pet).Sequence);
        for (int i = 0; i < 80 && pet.CurrentClip != "idle"; i++) pet.AdvanceAnimation();
        Assert.AreEqual("idle", pet.CurrentClip);
        Assert.AreEqual(("encourage", 1L), Expression(pet));
        pet.AdvanceAnimation();
        Assert.AreEqual(1L, Expression(pet).Sequence);
    }

    [STATestMethod]
    public void StopGestureClearsThePlayingExpressionEvenIfAlreadyIdle()
    {
        using var fixture = new DesktopPetTests.Fixture();
        fixture.Enable(DesktopPetCatalog.RealtimePartnerId);
        var pet = fixture.Pet;
        pet.ShowExpression("celebrate");
        Assert.AreEqual(("celebrate", 1L), Expression(pet));
        pet.StopGesture();
        Assert.AreEqual("idle", pet.CurrentClip);
        Assert.IsNull(Expression(pet).Cue);
        Assert.AreEqual(2L, Expression(pet).Sequence);
        pet.ShowExpression("celebrate");
        Assert.AreEqual(("celebrate", 3L), Expression(pet));
    }

    private static (string? Cue, long Sequence) Expression(DesktopPetWidget pet)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var type = typeof(DesktopPetWidget);
        return ((string?)type.GetField("_expression", flags)!.GetValue(pet),
            (long)type.GetField("_expressionSequence", flags)!.GetValue(pet)!);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}

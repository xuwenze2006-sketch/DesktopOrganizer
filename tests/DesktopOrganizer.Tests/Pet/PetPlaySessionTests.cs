namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PetPlaySessionTests
{
    [TestMethod]
    public void GuessingChoosesBeforeThePlayerAndResetsWhenExplicitlyEnded()
    {
        var random = new CountingRandom();
        var game = new PetPlaySession(random);
        Assert.IsFalse(game.TryPlay("布", PetTemperament.Gentle, out _));
        Assert.IsFalse(game.TryPlay("再来一局", PetTemperament.Gentle, out _));
        StringAssert.Contains(Play(game, "猜拳").Text, "石头");
        Assert.IsTrue(game.IsAwaitingMove);
        Assert.IsFalse(game.CanReplay);
        Assert.AreEqual(1, random.Calls);
        Assert.IsFalse(game.TryPlay("今天能学剪布吗？", PetTemperament.Gentle, out _));
        Assert.IsFalse(game.TryPlay("猜拳有什么技巧", PetTemperament.Gentle, out _));
        Play(game, "来猜拳");
        Assert.AreEqual(1, random.Calls, "重复开局保留已经选定的手势。");
        StringAssert.Contains(Play(game, "我出布！").Text, "你赢了");
        Assert.IsTrue(game.CanReplay);
        Assert.IsFalse(game.IsAwaitingMove);
        Assert.AreEqual(1, random.Calls, "玩家出手时无需再抽桌宠的手势。");
        Assert.IsFalse(game.TryPlay("布", PetTemperament.Gentle, out _));
        Play(game, "再来一局");
        StringAssert.Contains(Play(game, "剪刀").Text, "我赢了");
        Play(game, "再来一局");
        StringAssert.Contains(Play(game, "石头").Text, "平局");
        Assert.AreEqual(3, random.Calls);
        Play(game, "再来一局");
        Play(game, "结束猜拳");
        Assert.IsFalse(game.IsAwaitingMove || game.CanReplay);
        Assert.IsFalse(game.TryPlay("剪刀", PetTemperament.Gentle, out _));
        Assert.IsFalse(game.TryPlay("再来一局", PetTemperament.Gentle, out _));
        Assert.IsFalse(new PetPlaySession().TryPlay("石头", PetTemperament.Gentle, out _));
    }

    [TestMethod]
    public void EachTemperamentHasItsOwnVoiceAndRestDrawsDoNotRepeat()
    {
        var highFives = new HashSet<string>();
        var invitations = new HashSet<string>();
        foreach (var mood in new[] { PetTemperament.Gentle, PetTemperament.Playful, PetTemperament.Focused })
        {
            var game = new PetPlaySession(new CountingRandom());
            var five = Play(game, "击掌", mood);
            Assert.AreEqual("wave", five.Motion);
            Assert.IsTrue(highFives.Add(five.Text));
            Assert.IsTrue(invitations.Add(Play(game, "猜拳", mood).Text));
            string? previous = null;
            for (int i = 0; i < 10; i++)
            {
                var draw = Play(game, "抽休息签", mood);
                Assert.AreNotEqual(previous, draw.Text);
                previous = draw.Text;
            }
            StringAssert.Contains(Play(game, "石头", mood).Text, "平局");
        }
    }

    private static PetPlayReply Play(PetPlaySession game, string input, PetTemperament mood = PetTemperament.Gentle)
    {
        Assert.IsTrue(game.TryPlay(input, mood, out var reply));
        return reply;
    }

    private sealed class CountingRandom : Random
    {
        public int Calls { get; private set; }
        public override int Next(int maxValue) { Calls++; return 0; }
    }
}

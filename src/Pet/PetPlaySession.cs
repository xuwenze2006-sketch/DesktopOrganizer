namespace DesktopOrganizer;

internal readonly record struct PetPlayReply(string Text, string Motion, bool OffersHighFive = false);

internal sealed class PetPlaySession(Random? random = null)
{
    private static readonly string[] Hands = ["石头", "剪刀", "布"];
    private static readonly string[] BreakCards =
    [
        "寻色签 · 抬起头，看远处有没有一样蓝色的东西。",
        "听风签 · 安静十秒，听听离你最远的声音。",
        "涂鸦签 · 随手画一只闭着眼睛的小猫。",
        "光影签 · 找找身边哪样东西的影子最有意思。",
        "漫步签 · 离开座位走几步，回来讲讲你看见了什么。",
        "片名签 · 如果刚才这段学习是一部电影，你想给它起什么名字？"
    ];

    private readonly Random _random = random ?? Random.Shared;
    private string? _petHand;
    private int _rounds;
    private int _lastBreakCard = -1;

    public bool IsAwaitingMove => _petHand is not null;
    public bool CanReplay => _rounds > 0 && !IsAwaitingMove;

    public bool TryPlay(string input, PetTemperament temperament, out PetPlayReply reply)
    {
        string command = input.Trim().TrimEnd('。', '！', '!', '？', '?').TrimEnd();
        switch (command)
        {
            case "击掌" or "击个掌" or "和我击掌":
                reply = new(Voice(temperament, "把手伸过来。啪，我们是一队的。", "啪！这一掌有回声。", "击掌。搭档就位。"), "wave", OffersHighFive: true);
                return true;
            case "抽休息签" or "抽一张休息签" or "抽个休息签" or "休息签":
                int card = _random.Next(_lastBreakCard < 0 ? BreakCards.Length : BreakCards.Length - 1);
                if (_lastBreakCard >= 0 && card >= _lastBreakCard) card++;
                _lastBreakCard = card;
                reply = new(Voice(temperament, "给你翻一张。", "当当，翻到啦！", "本次休息任务。") + BreakCards[card], "reply");
                return true;
            case "猜拳" or "来猜拳" or "来一局猜拳" or "和我猜拳" or "石头剪刀布":
            case "再来一局" when _rounds > 0 || _petHand is not null:
                _petHand ??= Hands[_random.Next(Hands.Length)];
                string invite = Voice(temperament, "我已经选好了，你慢慢挑。", "我的手藏好啦，看看咱俩谁猜中！", "我已出手，轮到你。");
                reply = new($"{invite}回「石头」「剪刀」或「布」。", "wave");
                return true;
            case "结束猜拳" or "退出猜拳" or "不玩了" when _rounds > 0 || _petHand is not null:
                _petHand = null;
                _rounds = 0;
                reply = new(Voice(temperament, "收手。下次想玩再叫我。", "收拳！下回我还有绝招。", "本次猜拳结束。"), "reply");
                return true;
        }

        string hand = command.StartsWith("我出", StringComparison.Ordinal) ? command[2..] : command;
        if (_petHand is null || hand is not ("石头" or "剪刀" or "布"))
        {
            reply = default;
            return false;
        }

        string verdict = (hand, _petHand) switch
        {
            _ when hand == _petHand => Voice(temperament, "平局，我们想到一起去了。", "平局！是不是偷偷学我？", "平局，两边出手相同。"),
            ("石头", "剪刀") or ("剪刀", "布") or ("布", "石头") =>
                Voice(temperament, "你赢了，这一分给你。", "你赢了！被你识破啦。", "你赢了，拿下一局。"),
            _ => Voice(temperament, "我赢了，谢谢你陪我玩。", "我赢了！这招叫出其不意。", "我赢了，这轮拿下。")
        };
        _rounds++;
        reply = new($"第 {_rounds} 局，你出{hand}，我出{_petHand}。{verdict}想继续就说「再来一局」。", "touch");
        _petHand = null;
        return true;
    }

    private static string Voice(PetTemperament temperament, string gentle, string playful, string focused) =>
        temperament switch { PetTemperament.Playful => playful, PetTemperament.Focused => focused, _ => gentle };
}

namespace DesktopOrganizer;

internal enum PetTemperament { Gentle, Playful, Focused }

internal sealed record PetPersonality(PetTemperament Temperament, string Description)
{
    internal static PetPersonality Default { get; } = new(PetTemperament.Gentle, "");

    internal string Name => Say("温柔同桌", "俏皮搭子", "沉稳教练");

    internal string ChatStyle => Say(
        "像温柔的同桌，认真听对方说话。需要鼓励时，用一句贴合眼前这件事的话陪对方起步。",
        "像爱接话的玩伴，语气轻快，偶尔开个贴合话题的小玩笑。对方认真或低落时也认真听。",
        "像沉稳的教练，说话简洁、具体。对方想行动时给一个能马上做的小步骤，闲聊时也可以放松。");

    internal string Greeting() => Say("你来啦，坐我旁边吧。", "哎，刚好！我这儿空着一个搭子位。", "我在。今天想从哪件事开始？");
    internal string Goodnight() => Say("去休息吧，回来再聊。", "我也收工啦，梦里见！", "今天先收工。好好休息。");
    internal string Listen() => Say("嗯，我听着。先把书放一放，歇口气吧。", "那咱们先松松肩，喘口气再说。", "先休息一会儿。准备好了，再选一件小事开始。");
    internal string Celebrate() => Say("真替你高兴。刚才是哪一步让你一下想明白了？", "耶，拿下！刚才哪一步最漂亮？", "做到了。记住刚才奏效的那一步，下次还能用。");
    internal string SmallerStep() => Say("先不用想完整答案。把确定的那一点写下来，我等你。",
        "我们把难度调低一格。只圈出看不懂的第一个词，好不好？", "先分两行写。第一行写已知，第二行写想弄清的事。");
    internal string Breakthrough() => Say("刚才还卡在那儿，现在你自己走通了。哪一步最有用？",
        "刚才那关被你打通啦！快说说，是哪一招？", "你解决了刚才的难点。记一下转折在哪一步。");
    internal string Refreshed() => Say("缓过来就好。挑件轻松的小事慢慢接上吧。",
        "电量回来了！先挑个小任务热热身？", "先用两分钟回顾上次停下的位置。");
    internal string Recall() => Say("先合上书，试着用自己的话讲一遍。我听着。",
        "换你当老师！不看答案，给我讲讲最妙的那一步？", "盖住答案，独立复述关键步骤，再对照检查。");
    internal string Encourage() => Say("挑个最容易下手的地方吧，我陪你开个头。",
        "要不先写第一行？空白页就算被我们攻下了。", "把眼前这件事拆小一点。先做第一步就好。");
    internal string OfflineHelp() => Say("我在呢。现在可以陪你「抽休息签」或「猜拳」。",
        "搭子在此！要玩就喊「猜拳」，想碰个手就喊「击掌」。", "可以跟我说「加油」，也可以用「抽休息签」换个节奏。")
        + " 想聊别的话题，可以在系统设置里连接 DeepSeek。";
    internal string Wake() => Say("嗯，醒了。你回来啦。", "到！刚才差点在梦里多睡一轮。", "我准备好了。你呢？");
    internal string LookAtPartner() => Say("看到了，我们都在。", "对上眼了！谁先笑谁输。", "默契不错。");
    internal string Sway() => Say("轻轻晃两下，肩膀也放松一点。", "左一下，右一下，这回拍子对了！", "一起松松肩，慢慢来。");

    internal string HighFiveInvitation() => Say("手给你。点一下我的掌心，我们碰个掌。",
        "猜猜哪只手？举起来啦，点我的掌心！", "准备好。点一下我的掌心。");

    internal string HighFiveResult(bool hit) => hit
        ? Say("啪，碰到了。我们是一队的。", "啪！这一掌有回声。", "啪。击掌完成，搭档。")
        : Say("我先把手收回来，下次再碰掌。", "收手啦，下次记得接招！", "先收手，准备好再来。");

    internal string Touch(FocusCountdownState state, bool isBreak, string remaining, string? nextTitle, bool alternate)
    {
        if (state == FocusCountdownState.Paused)
            return Say($"计时停在 {remaining}，准备好了再继续。", $"暂停键按住啦，{remaining} 留着呢。", $"已暂停，剩余 {remaining}。");
        if (state == FocusCountdownState.Running)
            return isBreak
                ? Say($"还有 {remaining} 可以歇一会儿。", $"休息时间还剩 {remaining}，伸个大懒腰？", $"休息还剩 {remaining}，抬头看看远处。")
                : Say($"我在。还有 {remaining}，按你的节奏来。", $"给你安静地打个气。还剩 {remaining}！", $"还剩 {remaining}。先把手上的一步做完。");
        if (nextTitle is not null)
            return Say($"日程里有「{nextTitle}」，想从这里开始吗？", $"轮到「{nextTitle}」上场啦，搭子就位！", $"下一项是「{nextTitle}」。准备好就开始。");
        return alternate
            ? Say("我在听，今天有什么想说的吗？", "来猜拳？在气泡里发「猜拳」，我就出招。", "给自己留口气。要不要抽张休息签？")
            : Say("嗯？靠一会儿也好。", "抓到我啦！换我给你击个掌？", "收到。想继续学习，还是先聊两句？");
    }

    internal string RoundStarted(bool isBreak, int minutes, string? title)
    {
        if (isBreak) return Say($"有 {minutes} 分钟可以歇一歇，手也放松一下。",
            $"休息铃！这 {minutes} 分钟用来伸懒腰。", $"休息 {minutes} 分钟。起身走几步吧。");
        if (title is null) return Say($"这 {minutes} 分钟，我陪你专注。",
            $"{minutes} 分钟，开局！我在旁边给你加油。", $"专注 {minutes} 分钟。先做手头的一件事。");
        return Say($"这 {minutes} 分钟，一起做「{title}」。", $"「{title}」开场！这 {minutes} 分钟，我给你助阵。",
            $"专注 {minutes} 分钟。现在做「{title}」。");
    }

    internal string RoundCompleted(bool isBreak) => isBreak
        ? Say("休息时间到了。舒展好了吗？", "休息铃响啦，要不要看看下一项？", "休息结束。准备好再开始下一段。")
        : Say("这一轮结束了。抬头歇歇眼睛吧。", "这一轮到点！隔着屏幕也要和你击个掌。", "本轮计时结束。歇一会儿，再看下一项。");

    private string Say(string gentle, string playful, string focused) => Temperament switch
    {
        PetTemperament.Playful => playful,
        PetTemperament.Focused => focused,
        _ => gentle
    };
}

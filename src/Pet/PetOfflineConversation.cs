namespace DesktopOrganizer;

// 只保存上一句的类型，不保留原文。作坊和桌面各用自己的会话。
internal sealed class PetOfflineConversation(TimeProvider? clock = null)
{
    private enum Situation { Stuck, Tired, Succeeded }
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private (Situation Kind, PetTemperament Temperament, long At)? _last;

    internal void Reset() => _last = null;

    internal PetPlayReply? Reply(string input, PetPersonality persona)
    {
        long now = _clock.GetTimestamp();
        Situation? last = _last is { } item && item.Temperament == persona.Temperament &&
            _clock.GetElapsedTime(item.At, now) < TimeSpan.FromMinutes(5) ? item.Kind : null;
        Reset();
        var text = input.Trim().TrimEnd('。', '！', '!');
        PetPlayReply Respond(Situation kind, string message, string cue)
        {
            _last = (kind, persona.Temperament, now);
            return new(message, cue);
        }
        switch (text)
        {
            case "有点累" or "我有点累" or "今天有点累" or "我今天有点累" or "今天有点累了" or "我想歇会儿":
                return Respond(Situation.Tired, persona.Listen(), "listen");
            case "好多了" or "我好多了" or "休息好了" when last == Situation.Tired:
                return new(persona.Refreshed(), "encourage");
            case "我学不进去" or "学不进去" or "我卡住了" or "这题好难" or "我想放弃了":
                return Respond(Situation.Stuck, last == Situation.Stuck ? persona.SmallerStep() : persona.Encourage(), "encourage");
            case "还是不会" or "还是不行" or "怎么开始" when last == Situation.Stuck:
                return Respond(Situation.Stuck, persona.SmallerStep(), "encourage");
            case "我学会了" or "我终于学会了" or "我做到了" or "我写完作业了" or "我做出来了":
                return Respond(Situation.Succeeded, last == Situation.Stuck ? persona.Breakthrough() : persona.Celebrate(), "celebrate");
            case "接下来呢" or "然后呢" or "接下来呢？" or "然后呢？" when last == Situation.Succeeded:
                return new(persona.Recall(), "think");
        }

        return StudyPetIntent.Reaction(input) switch
        {
            "wave" => new(persona.Greeting(), "wave"),
            "rest" => new(persona.Goodnight(), "rest"),
            "touch" => new(persona.Encourage(), "touch"),
            _ => null
        };
    }
}

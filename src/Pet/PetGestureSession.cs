using System.Text.RegularExpressions;

namespace DesktopOrganizer;

// 只接管完整的动作请求，不从聊天、日程或否定句中摘取关键词。
internal sealed class PetGestureSession(TimeProvider? clock = null)
{
    private static readonly Regex Request = new(
        @"\A(?:请你?|可以|能不能|能|麻烦你?|你能|你可以)?(?:向我|对我|给我|跟我|让我)?" +
        @"(?<action>挥挥手|挥手|挥个手|挥一下手|眨眼|眨眨眼|摸摸头|摸头|摸一下头|休息一下|去休息|睡一会儿|醒醒|唤醒|起床|相视|相视一笑|牵手轻摆|牵手|停止动作|停一下|再来一次|再来一遍|再做一次|换一个动作|换个动作|换一个)" +
        @"(?:吧|呀|啦|吗|好吗|好不好|可以吗)?\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private (string Character, string Motion, long Timestamp)? _previous;

    internal bool IsReplay { get; private set; }
    internal void Reset()
    {
        _previous = null;
        IsReplay = false;
    }

    internal bool TryRespond(string input, PetPersonality personality, string characterId, out PetPlayReply reply)
    {
        reply = default;
        long now = _clock.GetTimestamp();
        string? previous = _previous is { } last && last.Character == characterId &&
            _clock.GetElapsedTime(last.Timestamp, now) < TimeSpan.FromMinutes(1) ? last.Motion : null;
        Reset();
        var text = input.Trim().TrimEnd('。', '！', '!', '？', '?').TrimEnd();
        if (text.Length is 0 or > 24) return false;
        var command = Request.Match(text).Groups["action"].Value;
        bool duo = characterId == DesktopPetCatalog.SunsetDuoId;
        string? motion = command switch
        {
            "挥挥手" or "挥手" or "挥个手" or "挥一下手" => "wave",
            "眨眼" or "眨眨眼" when characterId == DesktopPetWidget.CatCharacterId => "wave",
            "摸摸头" or "摸头" or "摸一下头" => "touch",
            "相视" or "相视一笑" when duo => "touch",
            "牵手轻摆" or "牵手" when duo => "sway",
            "休息一下" or "去休息" or "睡一会儿" => "rest",
            "醒醒" or "唤醒" or "起床" => "wake",
            "停止动作" => "stop",
            "停一下" when previous != null => "stop",
            "再来一次" or "再来一遍" or "再做一次" => previous,
            "换一个动作" or "换个动作" or "换一个" => previous switch
            {
                null => null,
                "wave" => "touch",
                "touch" when duo => "sway",
                "rest" => "wake",
                _ => "wave"
            },
            _ => null
        };
        if (motion == null) return false;
        string Say(string gentle, string playful, string focused) => personality.Temperament switch
        {
            PetTemperament.Playful => playful,
            PetTemperament.Focused => focused,
            _ => gentle
        };
        string message = motion switch
        {
            "wave" when characterId == DesktopPetWidget.CatCharacterId =>
                Say("眨眨眼，跟你打个招呼。", "喵！收到我的眨眼暗号了吗？", "慢眨一下。收到。"),
            "wave" => Say("嗨，我在这儿呢。", "这边这边！看到我了嘛？", "收到，向你打个招呼。"),
            "touch" when duo => personality.LookAtPartner(),
            "touch" => Say("嗯，轻轻的，刚刚好。", "嘿嘿，头发要被揉乱啦。", "谢谢。一起放松一下。"),
            "rest" => Say("好，我趴一会儿。想叫我就说「醒醒」。", "进入小憩模式！喊「醒醒」就回来。", "我先歇一会儿。说「醒醒」叫我。"),
            "wake" => personality.Wake(),
            "sway" => personality.Sway(),
            _ => Say("好，停下了。我在旁边陪你。", "收！这就安静下来。", "动作已停。")
        };
        IsReplay = motion == previous && command.StartsWith('再');
        if (IsReplay) message = Say("好，再来一次。", "返场啦！", "再做一遍。");
        if (motion != "stop") _previous = (characterId, motion, now);
        reply = new(message, motion);
        return true;
    }

    internal static bool Perform(DesktopPetWidget pet, string motion, bool replay = false)
    {
        if (!pet.CanPerformGesture) return false;
        if (replay && pet.TryReplayCurrentGesture(motion)) return true;
        bool duo = pet.CharacterId == DesktopPetCatalog.SunsetDuoId;
        switch (motion)
        {
            case "wave": pet.Wave(); break;
            case "touch" when duo: pet.LookAtPartner(); break;
            case "touch": pet.ReactToTouch(); break;
            case "sway" when duo: pet.SwayHands(); break;
            case "rest": pet.Rest(); break;
            case "wake": pet.WakeUp(); break;
            case "stop": pet.StopGesture(); break;
            default: return false;
        }
        return true;
    }
}

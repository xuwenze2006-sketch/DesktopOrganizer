using System.Globalization;
using System.Text.RegularExpressions;

namespace DesktopOrganizer;

internal static class StudyAvailability
{
    private const string Number = @"[0-9零〇一二两三四五六七八九十百千]{1,7}";
    private const string Period = @"(?:凌晨|清晨|早上|上午|中午|下午|傍晚|晚上|今晚)";
    private const string Clock = Number + @"\s*(?::\s*\d{1,2}|[点时](?:钟)?\s*(?:半|一刻|三刻|" + Number + @"\s*分?)?)";
    private const string RangePattern = @"(?:(?:从\s*)?(?<now>现在|接下来)(?:开始|起)?|(?<p1>" + Period +
        @")?\s*(?<from>" + Clock + @"))\s*(?:到|至|[-~～—–])\s*(?<p2>" + Period + @")?\s*(?<to>" + Clock + @")(?![0-9])";
    private static readonly Regex Range = new(RangePattern);
    private static readonly Regex Time = new(
        @"^(?<h>" + Number + @")\s*(?::\s*(?<m>\d{1,2})|[点时]钟?\s*(?:(?<part>半|一刻|三刻)|(?<m>" + Number + @")\s*分?)?)$");
    private const string DurationValue = @"(?:(?<hour>" + Number + @")\s*个?(?<half>半)?小时(?:\s*(?<minute>" +
        Number + @")\s*分钟)?|(?<half>半)个?小时|(?<minute>" + Number + @")\s*分钟)";
    private static readonly Regex Duration = new(
        @"(?:(?<period>" + Period + @"|现在|今天|接下来)\s*(?:只有|还有|有|剩下|只剩|能学|可用)?|只有|还有|只剩|剩下|可用|^)\s*" + DurationValue);

    // Match a complete, unconditional constraint; compound instructions remain a conversation with the model.
    private const string ChangePrefix = @"^(?:(?:我)?(?:临时|突然)有事\s*[,，]\s*)?(?:我)?";
    private static readonly Regex CutoffChange = new(ChangePrefix + @"(?:今天|今日)?(?<period>" + Period +
        @")?(?:(?:我)?(?:最多)?只能(?:学(?:习)?)?到\s*(?<endPeriod>" + Period + @")?\s*(?<end>" + Clock +
        @")|(?<end>" + Clock + @")\s*(?:我)?(?:要|得|必须)(?:出门|离开|走))了?$");
    private static readonly Regex DurationChange = new(ChangePrefix +
        @"(?<scope>现在|接下来|今天|今日|今晚|晚上)?(?:我)?(?:一共|总共|临时|突然)?(?:(?<reduce>少(?:了)?|缩短(?:了)?)|只剩(?:下)?|只有|就剩(?:下)?)\s*" +
        DurationValue + @"(?:的?(?:学习)?时间)?了?$");
    private static readonly Regex BusyChange = new(ChangePrefix + @"(?:今天|今日)?(?:(?<span>(?:从\s*)?" + RangePattern +
        @")|(?:接下来|现在)(?:的)?\s*" + DurationValue + @")(?:我)?(?:没空|没时间(?:学习)?|要开会|要上课)了?$");

    internal static bool IsPrioritized(string request, string title) =>
        Regex.IsMatch(request, @"(?:先做|先学|先写|先看|先练|先复习|优先(?:做|学|安排|复习)?)\s*" + Regex.Escape(title),
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Recognize a declaration of availability, not just a time-shaped substring of an instruction.
    private static readonly Regex AvailabilityWords = new(
        @"^(?:[\s\p{P}]|今天|今日|我|从|在|有空|空闲|有时间|有|可用|可以|能|用于|学习|的|时间|时段|都|和|以及|还有|帮我|请|安排一下)*$");
    private static readonly Regex TaskSuffix = new(
        @"(?:先做|先学|先写|先看|先练|先复习|优先做|优先学|复习|安排|学习|学).+?$");
    private static readonly Regex ScheduleModifier = new(
        @"没空|没时间|不能|不可|不行|不方便|除外|排除|除了|扣除|提前|推迟|延后|重排|改到|改成|改为|改期|挪到|上课|开会|占用|截止|结束|之前|之后|明天|明晚|后天|昨天|下周");

    private static bool IsAvailabilityStatement(string remainder)
    {
        if (AvailabilityWords.IsMatch(remainder)) return true;
        var task = TaskSuffix.Match(remainder);
        return task.Success && AvailabilityWords.IsMatch(remainder[..task.Index]) &&
            !Regex.IsMatch(task.Value, Number + @"\s*(?:点|时|分钟|[:：]|个?小时)|半小时|" + Period);
    }

    public static bool TryParse(string request, DateTimeOffset now, out StudyWindow[] windows) =>
        TryParse(request, now, out windows, out _);

    internal static bool TryParse(string request, DateTimeOffset now, out StudyWindow[] windows, out bool isDuration)
    {
        windows = [];
        isDuration = false;
        if (string.IsNullOrWhiteSpace(request) || request.Length > 4096) return false;
        string input = request.Normalize(NormalizationForm.FormKC).Trim();
        if (ScheduleModifier.IsMatch(input)) return false;
        var parsed = new List<StudyWindow>();
        foreach (Match match in Range.Matches(input))
        {
            string period = match.Groups["p1"].Value;
            var endPeriod = match.Groups["p2"];
            int start = now.Hour * 60 + now.Minute;
            if (!match.Groups["now"].Success && !TryClock(match.Groups["from"].Value.Trim(), period, out start)) return false;
            if (!TryClock(match.Groups["to"].Value.Trim(), endPeriod.Success ? endPeriod.Value : period, out int end) ||
                start >= end) return false;
            parsed.Add(new(start, end));
        }
        if (parsed.Count > 0)
        {
            if (!IsAvailabilityStatement(Range.Replace(input, ""))) return false;
            var ordered = parsed.OrderBy(span => span.StartMinute).ToArray();
            for (int i = 1; i < ordered.Length; i++)
                if (ordered[i].StartMinute < ordered[i - 1].EndMinute) return false;
            windows = ordered;
            return true;
        }
        // A duration without an explicit start is a suggestion that can be edited in the draft.
        var durations = Duration.Matches(input);
        if (durations.Count != 1 || !IsAvailabilityStatement(Duration.Replace(input, ""))) return false;
        var groups = durations[0].Groups;
        if (groups["period"].Value is not ("" or "现在" or "接下来" or "今天" or "晚上" or "今晚")) return false;
        if (!TryMinutes(groups, out int total)) return false;
        int from = now.Hour * 60 + now.Minute;
        if (groups["period"].Value is "今晚" or "晚上") from = Math.Max(19 * 60, from);
        if (from + total > 1440) return false;
        windows = [new(from, from + total)];
        isDuration = true;
        return true;
    }

    internal static bool TryParseChange(string text, DateTimeOffset now, DailyStudyPlan basis, out StudyTimeChange change)
    {
        change = default!;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 200 || basis.Windows.Length == 0 ||
            basis.Date != DateOnly.FromDateTime(now.DateTime)) return false;
        string input = text.Normalize(NormalizationForm.FormKC).Trim().TrimEnd('。', '.', '!').TrimEnd();
        int currentMinute = now.Hour * 60 + now.Minute;

        var cutoff = CutoffChange.Match(input);
        if (cutoff.Success)
        {
            string period = cutoff.Groups["endPeriod"].Success ? cutoff.Groups["endPeriod"].Value : cutoff.Groups["period"].Value;
            string clock = cutoff.Groups["end"].Value.Trim();
            if (!TryClock(clock, period, out int end)) return false;
            // “八点半” without a time of day could refer to either morning or evening.
            if (period.Length == 0 && end <= 12 * 60 && !clock.Contains(':')) return false;
            change = new(EndMinute: end);
            return true;
        }

        var duration = DurationChange.Match(input);
        if (duration.Success && TryMinutes(duration.Groups, out int minutes))
        {
            var scope = duration.Groups["scope"].Value;
            if (scope is "晚上" or "今晚" && currentMinute < 18 * 60 &&
                basis.Windows.Any(w => w.StartMinute < 18 * 60 && w.EndMinute > currentMinute)) return false;
            if (duration.Groups["reduce"].Success) change = new(ReduceMinutes: minutes);
            else if (scope is "现在" or "接下来")
            {
                if (currentMinute + minutes > 1440) return false;
                change = new(EndMinute: currentMinute + minutes);
            }
            else change = new(RemainingMinutes: minutes);
            return true;
        }

        var busy = BusyChange.Match(input);
        if (!busy.Success) return false;
        if (busy.Groups["span"].Success)
        {
            if (busy.Groups["from"].Success && !busy.Groups["p1"].Success &&
                !busy.Groups["from"].Value.Contains(':') && TryClock(busy.Groups["from"].Value.Trim(), "", out int from) &&
                from <= 12 * 60) return false;
            if (!TryParse(busy.Groups["span"].Value, now, out var spans) || spans.Length != 1) return false;
            change = new(BusyStartMinute: spans[0].StartMinute, BusyEndMinute: spans[0].EndMinute);
        }
        else
        {
            if (!TryMinutes(busy.Groups, out minutes) || currentMinute + minutes > 1440) return false;
            change = new(BusyStartMinute: currentMinute, BusyEndMinute: currentMinute + minutes);
        }
        return true;
    }

    private static bool TryMinutes(GroupCollection groups, out int total)
    {
        int hours = groups["hour"].Success ? ParseNumber(groups["hour"].Value) : 0;
        int minutes = groups["minute"].Success ? ParseNumber(groups["minute"].Value) : 0;
        total = hours * 60 + minutes + (groups["half"].Success ? 30 : 0);
        return hours is >= 0 and <= 24 && minutes is >= 0 and <= 1440 && total is >= 1 and <= 1440;
    }

    private static bool TryClock(string text, string period, out int minuteOfDay)
    {
        minuteOfDay = 0;
        var match = Time.Match(text);
        if (!match.Success) return false;
        int h = ParseNumber(match.Groups["h"].Value);
        int m = match.Groups["part"].Value switch
        {
            "一刻" => 15, "半" => 30, "三刻" => 45,
            _ => match.Groups["m"].Success ? ParseNumber(match.Groups["m"].Value) : 0
        };
        if (h is < 0 or > 24 || m is < 0 or > 59) return false;
        h = period switch
        {
            "下午" or "中午" when h is >= 1 and < 11 => h + 12,
            "下午" when h == 11 => 23,
            "傍晚" or "晚上" or "今晚" when h is >= 1 and <= 12 => h + 12,
            "凌晨" when h == 12 => 0,
            _ => h
        };
        minuteOfDay = h * 60 + m;
        return minuteOfDay <= 1440;
    }

    private static int ParseNumber(string text)
    {
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number)) return number;
        const string digits = "零一二三四五六七八九";
        int sum = 0, digit = -1, previousUnit = 10000;
        foreach (char ch in text)
        {
            int value = ch switch { '两' => 2, '〇' => 0, _ => digits.IndexOf(ch) };
            if (value >= 0)
            {
                if (digit > 0) return -1;
                digit = value;
                continue;
            }
            int unit = ch switch { '十' => 10, '百' => 100, '千' => 1000, _ => 0 };
            if (unit == 0 || unit >= previousUnit) return -1;
            sum += (digit < 0 ? 1 : digit) * unit;
            digit = -1;
            previousUnit = unit;
        }
        return sum + Math.Max(digit, 0);
    }
}

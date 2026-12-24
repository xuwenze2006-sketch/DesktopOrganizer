using System.Globalization;
using System.Text.RegularExpressions;

namespace DesktopOrganizer;

/// <summary>仅计算公历日期与自然日差；今天由调用方一次性提供。</summary>
internal static class DesktopDateCalculator
{
    internal const string Title = "日期小助手";
    private const string DateToken = @"(?:今天|[0-9]{4}-[0-9]{2}-[0-9]{2})";
    private static readonly Regex Expression = new(
        @"\A(?<left>" + DateToken + @")(?:\s*(?<op>[+-])\s*(?<right>" + DateToken + @"|[0-9]+))?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly string[] Weekdays = ["星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六"];

    internal static bool HasPrefix(string expression)
    {
        ReadOnlySpan<char> text = expression.AsSpan().TrimStart();
        return text.StartsWith("日期", StringComparison.Ordinal) &&
            (text.Length == 2 || char.IsWhiteSpace(text[2]));
    }

    internal static DesktopCalculation Evaluate(string expression, DateOnly today)
    {
        if (expression.Length > 160)
        {
            return Result(null, "日期算式太长，请分成几步计算。");
        }
        Match match = Expression.Match(expression.Trim().Replace('−', '-'));
        if (!match.Success)
        {
            return Result(null, "试试：今天 + 30，或 2026-12-31 - 今天；日期请写成 yyyy-MM-dd。");
        }
        if (!TryReadDate(match.Groups["left"].Value, today, out DateOnly left))
        {
            return InvalidDate();
        }
        if (!match.Groups["op"].Success)
        {
            return DateResult(left, "公历日期");
        }

        string operation = match.Groups["op"].Value;
        string rightText = match.Groups["right"].Value;
        if (rightText == "今天" || rightText.Contains('-'))
        {
            if (operation != "-")
            {
                return Result(null, "两个日期只能相减；推算日期请加减整数天数。");
            }
            if (!TryReadDate(rightText, today, out DateOnly right))
            {
                return InvalidDate();
            }
            int days = left.DayNumber - right.DayNumber;
            return Result(days.ToString(CultureInfo.InvariantCulture),
                $"天 · {Format(left)} − {Format(right)}；自然日差，同日为 0。");
        }

        if (!int.TryParse(rightText, NumberStyles.None, CultureInfo.InvariantCulture, out int offset))
        {
            return Result(null, "天数太大，请缩小天数。");
        }
        try
        {
            DateOnly date = left.AddDays(operation == "-" ? -offset : offset);
            return DateResult(date, $"从 {Format(left)} 按自然日推算，包含周末");
        }
        catch (ArgumentOutOfRangeException)
        {
            return Result(null, "结果超出公历日期范围（0001-01-01 至 9999-12-31）。");
        }
    }

    private static bool TryReadDate(string text, DateOnly today, out DateOnly date)
    {
        if (text == "今天")
        {
            date = today;
            return true;
        }
        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static string Format(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static DesktopCalculation DateResult(DateOnly date, string hint) =>
        Result(Format(date), $"{Weekdays[(int)date.DayOfWeek]} · {hint}。");
    private static DesktopCalculation InvalidDate() => Result(null, "日期不存在，请检查年月日（公历 yyyy-MM-dd）。");
    private static DesktopCalculation Result(string? value, string hint) => new(value, hint, Title);
}

using System.Globalization;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopDateCalculatorTests
{
    [TestMethod]
    [DataRow("日期 2024-02-28 + 1", "2024-02-29", "星期四")]
    [DataRow("日期 2024-02-28 + 2", "2024-03-01", "星期五")]
    [DataRow("日期 2025-01-01 - 1", "2024-12-31", "星期二")]
    [DataRow("日期 2026-10-20", "2026-10-20", "星期二")]
    [DataRow("日期 2024-03-01 - 2024-02-28", "2", "自然日")]
    [DataRow("日期 2024-02-28 - 2024-03-01", "-2", "自然日")]
    [DataRow("日期 2026-10-20 - 2026-10-20", "0", "自然日")]
    [DataRow(" 日期  2024-02-28+1 ", "2024-02-29", "星期四")]
    [DataRow("日期 2024-03-01 − 1", "2024-02-29", "星期四")]
    [DataRow("日期 0001-01-01", "0001-01-01", "星期一")]
    [DataRow("日期 9999-12-31", "9999-12-31", "星期五")]
    [DataRow("日期 9999-12-31 - 0001-01-01", "3652058", "自然日")]
    public void DateExpressions_ReturnCalendarResults(string expression, string expected, string hint)
    {
        DesktopCalculation result = DesktopSearchCalculator.Evaluate(expression);
        Assert.AreEqual(expected, result.Value);
        Assert.AreEqual("日期小助手", result.Title);
        StringAssert.Contains(result.Hint, hint);
    }

    [TestMethod]
    [DataRow("日期 2023-02-29")]
    [DataRow("日期 2024-13-01")]
    [DataRow("日期 2024-2-01")]
    [DataRow("日期 2024/02/01")]
    [DataRow("日期 2024-02-28 + 1.5")]
    [DataRow("日期 2024-02-28 + 1 天")]
    [DataRow("日期 2024-02-28 + 1 + 2")]
    [DataRow("日期 2024-02-28 + 2024-02-29")]
    [DataRow("日期 2024-02-28 * 2")]
    [DataRow("日期 0001-01-01 - 1")]
    [DataRow("日期 9999-12-31 + 1")]
    [DataRow("日期 2024-02-28 + 99999999999999999999")]
    [DataRow("日期 2024-02-28 + 2147483647")]
    [DataRow("日期 2024-02-28 - 2147483647")]
    [DataRow("日期 2024-02-28 - 2023-02-29")]
    [DataRow("日期")]
    [DataRow("日期 今天 +")]
    [DataRow("日期 ２０２４-０２-２８")]
    public void InvalidDatesAndOperations_DoNotReturnAValue(string expression)
    {
        DesktopCalculation result = DesktopSearchCalculator.Evaluate(expression);
        Assert.IsNull(result.Value);
        Assert.IsFalse(string.IsNullOrWhiteSpace(result.Hint));
        Assert.AreEqual("日期小助手", result.Title);
    }

    [TestMethod]
    [DataRow("日期 今天", "2026-10-20")]
    [DataRow("日期 今天 + 30", "2026-11-19")]
    [DataRow("日期 今天 - 30", "2026-09-20")]
    [DataRow("日期 2026-12-31 - 今天", "72")]
    [DataRow("日期 今天 - 2026-12-31", "-72")]
    [DataRow("日期 今天 - 今天", "0")]
    [DataRow("日期 今天 + 0", "2026-10-20")]
    public void Today_IsOneExplicitLocalDateForTheWholeExpression(string expression, string expected)
    {
        Assert.AreEqual(expected, DesktopSearchCalculator.Evaluate(expression, new DateOnly(2026, 10, 20)).Value);
    }

    [TestMethod]
    public void ExcessiveInput_RemainsBoundedAndGivesDateFeedback()
    {
        DesktopCalculation result = DesktopSearchCalculator.Evaluate("日期 今天 + " + new string('9', 160));
        Assert.IsNull(result.Value);
        StringAssert.Contains(result.Hint, "太长");
        Assert.AreEqual("日期小助手", result.Title);
    }

    [TestMethod]
    public void ExplicitDatePrefix_PreservesExistingNumericSubtractionAndCulture()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");
            Assert.AreEqual("1994", DesktopSearchCalculator.Evaluate("2026-12-20").Value);
            Assert.AreEqual("2024-02-29", DesktopSearchCalculator.Evaluate("日期 2024-02-28 + 1").Value);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }
}

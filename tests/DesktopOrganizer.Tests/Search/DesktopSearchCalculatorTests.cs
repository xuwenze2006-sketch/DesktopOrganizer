using System.Reflection;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopSearchCalculatorTests
{
    [STATestMethod]
    [DataRow("= (128 + 36) / 4", "41")]
    [DataRow("= 2 + 3 * 4", "14")]
    [DataRow("= -2 * (3 + 4)", "-14")]
    [DataRow("= 0.1 + 0.2", "0.3")]
    [DataRow("= .5 + 1.25", "1.75")]
    [DataRow("= 8 / 4 / 2", "1")]
    [DataRow("= 10 - 3 - 2", "5")]
    [DataRow("= 1--2", "3")]
    [DataRow("  = （12 × 3） ÷ 4 − 1", "8")]
    [DataRow("= 1 / 10000000000000000000000000000", "0.0000000000000000000000000001")]
    public void CalculationQuery_ShowsDecimalResultWithoutFileActions(string query, string expected)
    {
        var search = CreateSearch();
        search.QueryBox.Text = query;

        var card = search.FindName("CalculatorCard") as Border;
        Assert.IsNotNull(card, "以等号开头的查询应显示计算结果卡。");
        Assert.AreEqual(Visibility.Visible, card.Visibility);
        var result = search.FindName("CalculatorResultText") as TextBox;
        Assert.IsNotNull(result);
        Assert.AreEqual(expected, result.Text);
        Assert.IsEmpty(search.ResultsList.Items.Cast<object>());
        Assert.IsFalse(search.ResultActionPanel.IsEnabled);
        Assert.IsFalse(search.ViewSelector.IsEnabled);
    }

    [STATestMethod]
    public void EnteringAndLeavingCalculationMode_RestoresFileSearch()
    {
        var search = CreateSearch();
        search.ViewSelector.SelectedIndex = 1;
        search.QueryBox.Text = "report";
        Assert.AreEqual(1, search.ResultsList.Items.Count);

        search.QueryBox.Text = "= 6 * 7";
        Assert.IsNull(search.ResultsList.SelectedItem);
        Assert.IsFalse(search.CopyPathButton.IsEnabled);

        search.QueryBox.Text = "report";
        Assert.AreEqual(1, search.ResultsList.Items.Count);
        Assert.IsTrue(search.ResultActionPanel.IsEnabled);
        Assert.IsTrue(search.CopyPathButton.IsEnabled);
        Assert.IsTrue(search.ViewSelector.IsEnabled);
        Assert.AreEqual(1, search.ViewSelector.SelectedIndex);
        Assert.IsFalse(search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.None, false));
    }

    [TestMethod]
    [DataRow("", "输入一个算式")]
    [DataRow("   ", "输入一个算式")]
    [DataRow("1 / 0", "除数不能为 0")]
    [DataRow("1 / (2 - 2)", "除数不能为 0")]
    [DataRow("1 +", "请检查算式")]
    [DataRow("(1 + 2", "请检查算式")]
    [DataRow("1 + 2)", "请检查算式")]
    [DataRow("2(3 + 4)", "请检查算式")]
    [DataRow("1 2", "请检查算式")]
    [DataRow(".", "请检查算式")]
    [DataRow("1..2", "请检查算式")]
    [DataRow("1e3", "请检查算式")]
    [DataRow("50%", "请检查算式")]
    [DataRow("System.IO.File.Delete(1)", "请检查算式")]
    [DataRow("79228162514264337593543950335 + 1", "数值超出")]
    [DataRow("79228162514264337593543950336", "数值超出")]
    [DataRow("79228162514264337593543950335 * 2", "数值超出")]
    public void InvalidExpression_ExplainsFailureWithoutReturningAValue(string expression, string hint)
    {
        DesktopCalculation calculation = DesktopSearchCalculator.Evaluate(expression);
        Assert.IsNull(calculation.Value);
        StringAssert.Contains(calculation.Hint, hint);
    }

    [TestMethod]
    public void ExpressionLimits_AcceptBoundaryAndRejectExcessiveLengthOrDepth()
    {
        Assert.AreEqual("1", DesktopSearchCalculator.Evaluate(new string('+', 159) + "1").Value);
        DesktopCalculation tooLong = DesktopSearchCalculator.Evaluate(new string('+', 160) + "1");
        Assert.IsNull(tooLong.Value);
        StringAssert.Contains(tooLong.Hint, "算式太长");
        Assert.AreEqual("1", DesktopSearchCalculator.Evaluate(new string('(', 32) + "1" + new string(')', 32)).Value);
        DesktopCalculation tooDeep = DesktopSearchCalculator.Evaluate(new string('(', 33) + "1" + new string(')', 33));
        Assert.IsNull(tooDeep.Value);
        StringAssert.Contains(tooDeep.Hint, "括号嵌套过深");
    }

    [TestMethod]
    public void DecimalResult_RemainsReusableAcrossSystemCultures()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.AreEqual("0.3", DesktopSearchCalculator.Evaluate("0.1 + 0.2").Value);
            string? tiny = DesktopSearchCalculator.Evaluate("1 / 10000000000000000000000000000").Value;
            Assert.IsNotNull(tiny);
            Assert.AreEqual("1", DesktopSearchCalculator.Evaluate(tiny + " * 10000000000000000000000000000").Value);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [STATestMethod]
    public void CopyCalculation_ButtonAndShortcutsCopyOnlyResultAndKeepQuery()
    {
        var copied = new List<string>();
        var search = CreateSearch(copied.Add);
        search.QueryBox.Text = "= 6 * 7";
        bool closed = false;
        search.Closed += (_, _) => closed = true;

        search.CopyCalculationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.IsTrue(search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.None, false));
        Assert.IsTrue(search.TryExecuteCalculatorShortcut(Key.C, ModifierKeys.Control | ModifierKeys.Shift, false));
        CollectionAssert.AreEqual(new[] { "42", "42", "42" }, copied);
        Assert.IsFalse(closed);
        Assert.AreEqual("= 6 * 7", search.QueryBox.Text);
        StringAssert.Contains(search.CopyFeedbackText.Text, "已复制计算结果");

        Assert.IsTrue(search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.None, true));
        Assert.IsTrue(search.TryExecuteCalculatorShortcut(Key.C, ModifierKeys.Control | ModifierKeys.Shift, true));
        Assert.IsFalse(search.TryExecuteCalculatorShortcut(Key.C, ModifierKeys.Control, false));
        Assert.IsFalse(search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.Control, false));
        Assert.IsFalse(search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.Shift, false));
        Assert.IsFalse(search.TryExecuteCalculatorShortcut(Key.C, ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt, false));
        Assert.AreEqual(3, copied.Count, "重复按键和其它修饰键不应再次复制。");

        search.QueryBox.Text = "= 7 * 8";
        Assert.AreEqual(Visibility.Collapsed, search.CopyFeedbackText.Visibility);
        Assert.IsTrue(search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.None, false));
        Assert.AreEqual("56", copied[^1]);
    }

    [STATestMethod]
    public void RoutedEnter_UsesCurrentModifiersAndCopiesOnlyWithoutModifiers()
    {
        var copied = new List<string>();
        ModifierKeys modifiers = ModifierKeys.Shift;
        var search = CreateSearch(copied.Add, readModifiers: () => modifiers);
        search.QueryBox.Text = "= 6 * 7";
        void Enter() => search.QueryBox.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
            new TestPresentationSource(), 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

        Enter();
        modifiers = ModifierKeys.Control;
        Enter();
        Assert.AreEqual(0, copied.Count);
        modifiers = ModifierKeys.None;
        Enter();
        CollectionAssert.AreEqual(new[] { "42" }, copied);
    }

    [STATestMethod]
    public void EnterRoutedFromQuery_CopiesOnceAndConsumesTheKey()
    {
        var copied = new List<string>();
        var search = CreateSearch(copied.Add);
        search.QueryBox.Text = "= 6 * 7";
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, new TestPresentationSource(), 0, Key.Enter)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent
        };
        search.QueryBox.RaiseEvent(key);
        Assert.IsTrue(key.Handled);
        CollectionAssert.AreEqual(new[] { "42" }, copied);
    }

    [STATestMethod]
    public void InvalidCalculation_ClearsPreviousResultAndNeverRunsFileActions()
    {
        var copied = new List<string>();
        var search = CreateSearch(copied.Add);
        search.QueryBox.Text = "report";
        object previousSelection = search.ResultsList.SelectedItem;
        search.QueryBox.Text = "= 6 * 7";
        search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.None, false);
        copied.Clear();
        search.QueryBox.Text = "= 1 / 0";

        Assert.AreEqual("—", search.CalculatorResultText.Text);
        Assert.IsFalse(search.CopyCalculationButton.IsEnabled);
        Assert.AreEqual(Visibility.Collapsed, search.CopyFeedbackText.Visibility);
        Assert.IsNull(search.ResultsList.SelectedItem);
        Assert.IsTrue(search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.None, false));
        Assert.IsTrue(search.TryExecuteCalculatorShortcut(Key.C, ModifierKeys.Control | ModifierKeys.Shift, false));
        search.CopyCalculationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        // 即使旧选择意外被外部事件恢复，计算模式仍必须阻止文件操作。
        search.ResultsList.Items.Add(previousSelection);
        search.ResultsList.SelectedItem = previousSelection;
        var execute = typeof(DesktopSearchWindow)
            .GetMethod("TryExecuteSelectedAction", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (DesktopSearchKeyboardAction action in Enum.GetValues<DesktopSearchKeyboardAction>())
        {
            Assert.IsFalse((bool)execute.Invoke(search, [action])!);
        }
        Assert.IsEmpty(copied);
    }

    [STATestMethod]
    public void CopyCalculation_ClipboardBusyAllowsRetry()
    {
        bool fail = true;
        string? copied = null;
        var search = CreateSearch(text =>
        {
            if (fail) throw new ExternalException("Clipboard is busy");
            copied = text;
        });
        search.QueryBox.Text = "= 6 * 7";
        search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.None, false);
        Assert.IsNull(copied);
        StringAssert.Contains(search.CopyFeedbackText.Text, "无法复制结果");
        Assert.IsTrue(search.CopyCalculationButton.IsEnabled);

        fail = false;
        search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.None, false);
        Assert.AreEqual("42", copied);
        StringAssert.Contains(search.CopyFeedbackText.Text, "已复制计算结果");
    }

    [STATestMethod]
    public void ExampleLink_FillsEditableExpressionAndShowsResult()
    {
        var search = CreateSearch();
        search.CalculatorExampleLink.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        Assert.AreEqual("= (128 + 36) / 4", search.QueryBox.Text);
        Assert.AreEqual(search.QueryBox.Text.Length, search.QueryBox.CaretIndex);
        Assert.AreEqual("41", search.CalculatorResultText.Text);
    }

    [STATestMethod]
    public void DateExamples_UseLocalTodayAndOfferEditableExpressions()
    {
        var clock = new ManualDateTimeProvider();
        var copied = new List<string>();
        var search = CreateSearch(copied.Add, clock);
        search.DateExampleLink.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        Assert.AreEqual("= 日期 今天 + 30", search.QueryBox.Text);
        Assert.AreEqual("2026-11-19", search.CalculatorResultText.Text);
        StringAssert.Contains(search.CalculatorHintText.Text, "星期四");
        StringAssert.Contains(search.CalculatorHintText.Text, "2026-10-20");
        Assert.AreEqual("日期小助手", search.CalculatorTitleText.Text);
        Assert.IsFalse(search.ViewSelector.IsEnabled);
        Assert.IsNull(search.ResultsList.SelectedItem);
        search.CopyCalculationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual("2026-11-19", copied.Single());

        search.DateDifferenceExampleLink.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        Assert.AreEqual("= 日期 2026-12-31 - 今天", search.QueryBox.Text);
        Assert.AreEqual(search.QueryBox.Text.Length, search.QueryBox.CaretIndex);
        Assert.AreEqual("72", search.CalculatorResultText.Text);
        StringAssert.Contains(search.CalculatorHintText.Text, "自然日");
        search.TryExecuteCalculatorShortcut(Key.C, ModifierKeys.Control | ModifierKeys.Shift, false);
        Assert.AreEqual("72", copied.Last());
    }

    [STATestMethod]
    public void DateCopy_AfterLocalMidnight_ReevaluatesTodayBeforeCopying()
    {
        var clock = new ManualDateTimeProvider();
        var copied = new List<string>();
        var search = CreateSearch(copied.Add, clock);
        search.QueryBox.Text = "= 日期 今天";
        Assert.AreEqual("2026-10-20", search.CalculatorResultText.Text);
        clock.UtcNow = clock.UtcNow.AddDays(1);
        search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.None, false);
        Assert.AreEqual("2026-10-21", copied.Single());
        Assert.AreEqual("2026-10-21", search.CalculatorResultText.Text);
        Assert.AreEqual("= 日期 今天", search.QueryBox.Text);
    }

    [STATestMethod]
    public void InvalidDate_ClearsOldResult_AndSwitchingModesRestoresTheCorrectTitle()
    {
        var copied = new List<string>();
        var search = CreateSearch(copied.Add, new ManualDateTimeProvider());
        search.QueryBox.Text = "= 日期 2024-02-29";
        search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.None, false);
        copied.Clear();
        search.QueryBox.Text = "= 日期 2023-02-29";
        Assert.AreEqual("—", search.CalculatorResultText.Text);
        Assert.IsFalse(search.CopyCalculationButton.IsEnabled);
        Assert.IsFalse(search.ResultActionPanel.IsEnabled);
        Assert.AreEqual(Visibility.Collapsed, search.CopyFeedbackText.Visibility);
        search.CopyCalculationButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.None, false);
        Assert.IsEmpty(copied);

        search.QueryBox.Text = "= 2026-12-20";
        Assert.AreEqual("1994", search.CalculatorResultText.Text);
        Assert.AreEqual("随手算", search.CalculatorTitleText.Text);
        search.QueryBox.Text = "report";
        Assert.AreEqual(Visibility.Collapsed, search.CalculatorCard.Visibility);
        Assert.AreEqual(1, search.ResultsList.Items.Count);
        Assert.IsTrue(search.ResultActionPanel.IsEnabled);
    }

    [STATestMethod]
    public void DateCopy_AfterMidnightOverflow_DoesNotCopyLastValidDate()
    {
        var clock = new ManualDateTimeProvider { UtcNow = new DateTimeOffset(9999, 12, 29, 16, 30, 0, TimeSpan.Zero) };
        var copied = new List<string>();
        var search = CreateSearch(copied.Add, clock);
        search.QueryBox.Text = "= 日期 今天 + 1";
        Assert.AreEqual("9999-12-31", search.CalculatorResultText.Text);
        clock.UtcNow = clock.UtcNow.AddDays(1);
        search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.None, false);
        Assert.IsEmpty(copied);
        Assert.AreEqual("—", search.CalculatorResultText.Text);
        Assert.IsFalse(search.CopyCalculationButton.IsEnabled);
    }

    [STATestMethod]
    [DataRow(760d, 520d, 1d, "= (128 + 36) / 4")]
    [DataRow(620d, 420d, 1d, "= 1 / 3")]
    [DataRow(620d, 420d, 2d, "= 1 / 3")]
    [DataRow(620d, 420d, 1d, "= 1 / 0")]
    [DataRow(620d, 420d, 1d, "= 日期 2026-10-20 + 30")]
    [DataRow(620d, 420d, 2d, "= 日期 2026-12-31 - 2026-10-20")]
    [DataRow(620d, 420d, 1d, "= 日期 9999-12-31 + 1")]
    public void CalculationCard_ResultAndActionsFitMinimumWindow(double width, double height, double scale, string query)
    {
        var search = CreateSearch();
        search.QueryBox.Text = query;
        search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.None, false);
        var root = (Grid)search.Content;
        search.Content = null;
        root.Background = Brushes.White;
        // 留出窗口边框和标题栏空间，不显示真实窗口。
        root.Measure(new Size(width - 48, height - 72));
        root.Arrange(new Rect(0, 0, width - 48, height - 72));
        root.UpdateLayout();

        Rect card = Bounds(search.CalculatorCard, root);
        Rect result = Bounds(search.CalculatorResultText, root);
        Rect hint = Bounds(search.CalculatorHintText, root);
        Rect copy = Bounds(search.CopyCalculationButton, root);
        var title = ((Grid)search.CalculatorCard.Child).Children.OfType<TextBlock>().Single();
        Assert.IsTrue(Bounds(title, root).Bottom <= result.Top + 1, "结果不能遮住卡片标题。");
        foreach (FrameworkElement element in new FrameworkElement[]
                 { search.CalculatorCard, search.CalculatorResultText, search.CalculatorHintText, search.CopyCalculationButton })
        {
            Rect bounds = Bounds(element, root);
            Assert.IsTrue(bounds.Left >= 0 && bounds.Right <= root.ActualWidth + 1, element.Name);
            Assert.IsTrue(bounds.Top >= 0 && bounds.Bottom <= root.ActualHeight + 1, element.Name);
        }
        string? outputDirectory = Environment.GetEnvironmentVariable("DESKTOPORGANIZER_CALCULATOR_QA_DIR");
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
            var bitmap = new RenderTargetBitmap(
                (int)Math.Ceiling((root.ActualWidth + 32) * scale),
                (int)Math.Ceiling((root.ActualHeight + 32) * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(outputDirectory,
                $"{(query.Contains("日期") ? "date" : "calculator")}-{width}-{scale}-{(search.CopyCalculationButton.IsEnabled ? "result" : "error")}.png"));
            encoder.Save(stream);
        }
        Assert.IsTrue(result.Bottom <= hint.Top + 1);
        Assert.IsTrue(hint.Bottom <= copy.Top + 1,
            $"错误提示或长结果不能遮住复制按钮。card={card}; result={result}; hint={hint}; copy={copy}");
        Assert.IsTrue(copy.Bottom <= card.Bottom + 1);
        Assert.AreEqual(Visibility.Collapsed, search.ResultActionPanel.Visibility);
    }

    private static Rect Bounds(FrameworkElement element, Visual ancestor) =>
        element.TransformToAncestor(ancestor).TransformBounds(new Rect(element.RenderSize));

    private sealed class TestPresentationSource : PresentationSource
    {
        public override Visual RootVisual { get; set; } = null!;
        public override bool IsDisposed => false;
        protected override CompositionTarget GetCompositionTargetCore() => null!;
    }

    private sealed class ManualDateTimeProvider : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 10, 19, 16, 30, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => UtcNow;
        public override TimeZoneInfo LocalTimeZone { get; } =
            TimeZoneInfo.CreateCustomTimeZone("Test-UTC+08", TimeSpan.FromHours(8), "Test-UTC+08", "Test-UTC+08");
    }

    private static DesktopSearchWindow CreateSearch(Action<string>? writeClipboard = null, TimeProvider? timeProvider = null,
        Func<ModifierKeys>? readModifiers = null)
    {
        var main = new MainWindow(startQuietly: false);
        var items = (Dictionary<string, string>)typeof(MainWindow)
            .GetField("_desktopItems", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(main)!;
        items.Clear();
        items["report.txt"] = @"D:\学习资料\report.txt";
        return new DesktopSearchWindow(main, writeClipboard ?? (_ => { }), timeProvider, readModifiers ?? (() => ModifierKeys.None));
    }
}

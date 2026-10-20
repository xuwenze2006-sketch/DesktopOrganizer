using System.Globalization;

namespace DesktopOrganizer
{
    internal sealed record DesktopCalculation(string? Value, string Hint, string Title = "随手算");

    /// <summary>有长度和嵌套限制的十进制四则运算，不执行脚本或访问外部数据。</summary>
    internal static class DesktopSearchCalculator
    {
        public static DesktopCalculation Evaluate(string expression, DateOnly? today = null)
        {
            if (expression.Length > 160)
            {
                return new(null, "算式太长，请分成几步计算。",
                    DesktopDateCalculator.HasPrefix(expression) ? DesktopDateCalculator.Title : "随手算");
            }
            if (DesktopDateCalculator.HasPrefix(expression))
            {
                return DesktopDateCalculator.Evaluate(expression.TrimStart()[2..],
                    today ?? DateOnly.FromDateTime(DateTime.Today));
            }
            if (string.IsNullOrWhiteSpace(expression))
            {
                return new(null, "输入一个算式，例如 (128 + 36) / 4。");
            }

            try
            {
                string normalized = expression.Replace('×', '*').Replace('÷', '/')
                    .Replace('−', '-').Replace('（', '(').Replace('）', ')');
                decimal value = new Parser(normalized).Read();
                return new(value.ToString("0.############################", CultureInfo.InvariantCulture),
                    "Enter 复制结果 · 支持小数和括号");
            }
            catch (DivideByZeroException)
            {
                return new(null, "除数不能为 0，请调整算式。");
            }
            catch (OverflowException)
            {
                return new(null, "数值超出计算范围，请缩小数值。");
            }
            catch (FormatException exception)
            {
                return new(null, exception.Message);
            }
        }

        private sealed class Parser(string text)
        {
            private int _position;

            public decimal Read()
            {
                decimal result = ReadSum(0);
                SkipWhitespace();
                if (_position != text.Length) throw InvalidExpression();
                return result;
            }

            private decimal ReadSum(int depth)
            {
                decimal value = ReadProduct(depth);
                while (true)
                {
                    if (Take('+')) value += ReadProduct(depth);
                    else if (Take('-')) value -= ReadProduct(depth);
                    else return value;
                }
            }

            private decimal ReadProduct(int depth)
            {
                decimal value = ReadOperand(depth);
                while (true)
                {
                    if (Take('*')) value *= ReadOperand(depth);
                    else if (Take('/')) value /= ReadOperand(depth);
                    else return value;
                }
            }

            private decimal ReadOperand(int depth)
            {
                bool negative = false;
                while (true)
                {
                    if (Take('+')) continue;
                    if (Take('-')) negative = !negative;
                    else break;
                }

                decimal value;
                if (Take('('))
                {
                    if (depth >= 32)
                        throw new FormatException("括号嵌套过深，请简化算式。");
                    value = ReadSum(depth + 1);
                    if (!Take(')')) throw InvalidExpression();
                }
                else
                {
                    int start = _position;
                    bool hasDigit = false;
                    bool hasPoint = false;
                    while (_position < text.Length)
                    {
                        char current = text[_position];
                        if (current is >= '0' and <= '9') hasDigit = true;
                        else if (current == '.' && !hasPoint) hasPoint = true;
                        else break;
                        _position++;
                    }
                    if (!hasDigit) throw InvalidExpression();
                    if (!decimal.TryParse(text.AsSpan(start, _position - start),
                            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
                        throw new OverflowException();
                }
                return negative ? -value : value;
            }

            private bool Take(char expected)
            {
                SkipWhitespace();
                if (_position >= text.Length || text[_position] != expected) return false;
                _position++;
                return true;
            }

            private void SkipWhitespace()
            {
                while (_position < text.Length && char.IsWhiteSpace(text[_position])) _position++;
            }

            private static FormatException InvalidExpression() =>
                new("请检查算式，支持四则运算、小数和括号。");
        }
    }
}

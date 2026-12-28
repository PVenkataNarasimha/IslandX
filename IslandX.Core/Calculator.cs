using System.Globalization;

namespace IslandX.Core;

/// <summary>
/// Sums typed in Search: + - × ÷ ^, brackets and per cents, as a pocket calculator counts them
/// ("240 + 18%" is 283.2, "15% of 240" is 36). It only reads numbers: nothing is ever run.
/// </summary>
public static class Calculator
{
    /// <summary>The answer; null when the text isn't a finished sum, is only a number, or has no answer (÷ 0).</summary>
    public static double? Evaluate(string? text, CultureInfo culture)
    {
        if (text is not { Length: > 0 and <= 200 })
        {
            return null;
        }
        var reader = new Reader(text, culture);
        double value = reader.Sum();
        return reader.Finished && double.IsFinite(value) ? value : null;
    }

    /// <summary>"1,234.5" to read, or "1234.5" to paste (<paramref name="grouped"/> false).</summary>
    public static string Format(double value, CultureInfo culture, bool grouped = true)
    {
        if (value != 0 && Math.Abs(value) is >= 1e15 or < 1e-9)
        {
            return value.ToString("0.#########e+0", culture);
        }
        // Through decimal: 15 digits, so 0.1 + 0.2 is 0.3.
        return Math.Round((decimal)value, 10).ToString(grouped ? "#,0.##########" : "0.##########", culture);
    }

    /// <summary>
    /// A number as people write it: with the culture's decimal sign, and thousands marks where they belong
    /// ("1,250", "1,00,000"). A mark anywhere else is taken for the decimal sign, so "1.5" works everywhere.
    /// </summary>
    public static bool TryNumber(string text, CultureInfo culture, out double value)
    {
        char point = culture.NumberFormat.NumberDecimalSeparator == "," ? ',' : '.', mark = point == ',' ? '.' : ',';
        string[] parts = text.Split(point);
        string whole = parts[0];
        if (whole.Contains(mark))
        {
            string[] groups = whole.Split(mark);
            if (groups[0].Length is > 0 and <= 3 && groups[^1].Length == 3 && groups[1..^1].All(g => g.Length is 2 or 3))
            {
                whole = string.Concat(groups);
            }
            else if (groups.Length == 2 && parts.Length == 1)
            {
                whole = $"{groups[0]}.{groups[1]}";
            }
        }
        value = 0;
        return parts.Length <= 2
            && double.TryParse(parts.Length == 2 ? $"{whole}.{parts[1]}" : whole, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Reads the text once from left to right; <see cref="_ok"/> turns false at the first thing it can't read.</summary>
    ref struct Reader(string text, CultureInfo culture)
    {
        int _at;
        int _operations;
        bool _ok = true;

        /// <summary>All of it was read, and there was something to work out.</summary>
        public bool Finished
        {
            get
            {
                Peek();
                return _ok && _at == text.Length && _operations > 0;
            }
        }

        char Peek()
        {
            while (_at < text.Length && char.IsWhiteSpace(text[_at]))
            {
                _at++;
            }
            return _at < text.Length ? text[_at] : '\0';
        }

        bool Take(params ReadOnlySpan<char> any)
        {
            if (!any.Contains(Peek()) || _at >= text.Length)
            {
                return false;
            }
            _at++;
            return true;
        }

        public double Sum()
        {
            double left = Product(out _);
            while (_ok)
            {
                int sign = Take('+') ? 1 : Take('-', '−', '–') ? -1 : 0;
                if (sign == 0)
                {
                    break;
                }
                _operations++;
                double right = Product(out bool percent);
                left += sign * (percent ? left * right : right); // "240 + 18%": 18% of the 240.
            }
            return left;
        }

        /// <param name="percent">It was one per cent and nothing else ("18%").</param>
        double Product(out bool percent)
        {
            double left = Signed(out percent);
            while (_ok)
            {
                if (Take('*', '×', '·', 'x', 'X') || TakeOf())
                {
                    left *= Signed(out _);
                }
                else if (Take('/', '÷'))
                {
                    left /= Signed(out _);
                }
                else
                {
                    break;
                }
                _operations++;
                percent = false;
            }
            return left;
        }

        /// <summary>"15% of 240"</summary>
        bool TakeOf()
        {
            Peek();
            if (!text.AsSpan(_at).StartsWith("of ", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            _at += 2;
            return true;
        }

        double Signed(out bool percent) => Take('-', '−', '–') ? -Signed(out percent) : Take('+') ? Signed(out percent) : Power(out percent);

        double Power(out bool percent)
        {
            double value = Value();
            percent = false;
            if (Take('^'))
            {
                _operations++;
                return Math.Pow(value, Signed(out _)); // From the right: 2^3^2 is 2^9.
            }
            if (Take('%'))
            {
                _operations++;
                percent = true;
                return value / 100;
            }
            return value;
        }

        double Value()
        {
            if (Take('('))
            {
                double inside = Sum();
                _ok &= Take(')');
                return inside;
            }
            Peek();
            int start = _at;
            while (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] is '.' or ','))
            {
                _at++;
            }
            if (_ok && TryNumber(text[start.._at], culture, out double number))
            {
                return number;
            }
            _ok = false;
            return 0;
        }
    }
}

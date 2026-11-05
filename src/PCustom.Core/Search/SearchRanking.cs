using System.Globalization;
using System.Text;

namespace PCustom.Core.Search;

/// <summary>How well a name matches what was typed: accents and case ignored; the start of the name beats the start of a word beats anywhere; initials ("vsc" → "Visual Studio Code") count too.</summary>
public static class SearchRanking
{
    /// <summary>0 = no match; higher is better.</summary>
    public static int Score(string name, string query)
    {
        var n = Fold(name);
        var q = Fold(query).Trim();
        if (q.Length == 0 || n.Length == 0) return 0;
        if (n == q) return 1000;
        if (n.StartsWith(q, StringComparison.Ordinal)) return 900 - Math.Min(n.Length, 200);
        var words = n.Split(new[] { ' ', '-', '_', '.', '(', ')' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.StartsWith(q, StringComparison.Ordinal))) return 700 - Math.Min(n.Length, 200);
        var all = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (all.Length > 1 && all.All(part => words.Any(w => w.StartsWith(part, StringComparison.Ordinal)))) return 600 - Math.Min(n.Length, 200);
        if (q.Length >= 2 && string.Concat(words.Select(w => w[0])).StartsWith(q, StringComparison.Ordinal)) return 500;
        if (q.Length >= 2 && n.Contains(q, StringComparison.Ordinal)) return 300 - Math.Min(n.Length, 200);
        return 0;
    }

    /// <summary>Lower case without accents ("Música" → "musica").</summary>
    public static string Fold(string s)
    {
        var d = s.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var b = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(c);
        return b.ToString().Normalize(NormalizationForm.FormC);
    }
}

/// <summary>Arithmetic typed in the search box: + - * / % ^, parentheses, decimals with "." or ",".</summary>
public static class Calculator
{
    public static double? TryEvaluate(string text)
    {
        var s = text.Replace(" ", "").Replace(',', '.').Replace('x', '*').Replace('×', '*').Replace('÷', '/');
        if (s.StartsWith('=')) s = s[1..];
        if (s.Length < 3 || !s.Any(char.IsDigit) || !s.Any(c => "+-*/%^".Contains(c))) return null;
        if (s.Any(c => !char.IsDigit(c) && !"+-*/%^().".Contains(c))) return null;
        var p = new Parser(s);
        try
        {
            var v = p.Expression();
            return p.AtEnd && double.IsFinite(v) ? v : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static string Format(double v) =>
        Math.Abs(v) >= 1e15 || (Math.Abs(v) < 1e-6 && v != 0) ? v.ToString("G10", CultureInfo.GetCultureInfo("es-ES"))
            : Math.Round(v, 10).ToString("#,0.##########", CultureInfo.GetCultureInfo("es-ES"));

    private sealed class Parser(string s)
    {
        private int _i;

        public bool AtEnd => _i == s.Length;

        public double Expression()
        {
            var v = Term();
            while (_i < s.Length && s[_i] is '+' or '-')
                v = s[_i++] == '+' ? v + Term() : v - Term();
            return v;
        }

        private double Term()
        {
            var v = Power();
            while (_i < s.Length && s[_i] is '*' or '/' or '%')
            {
                var op = s[_i++];
                var r = Power();
                v = op == '*' ? v * r : op == '/' ? v / r : v % r;
            }
            return v;
        }

        private double Power()
        {
            var v = Unary();
            if (_i < s.Length && s[_i] == '^')
            {
                _i++;
                return Math.Pow(v, Power());
            }
            return v;
        }

        private double Unary()
        {
            if (_i < s.Length && s[_i] is '-' or '+') return s[_i++] == '-' ? -Unary() : Unary();
            if (_i < s.Length && s[_i] == '(')
            {
                _i++;
                var v = Expression();
                if (_i >= s.Length || s[_i] != ')') throw new FormatException();
                _i++;
                return v;
            }
            var start = _i;
            while (_i < s.Length && (char.IsDigit(s[_i]) || s[_i] == '.')) _i++;
            if (start == _i) throw new FormatException();
            return double.Parse(s[start.._i], CultureInfo.InvariantCulture);
        }
    }
}

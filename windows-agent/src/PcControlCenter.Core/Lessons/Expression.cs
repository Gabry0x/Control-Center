using System.Globalization;

namespace PcControlCenter.Core.Lessons;

/// <summary>A function of x written by a model: only arithmetic and a few known functions, nothing is executed.</summary>
public sealed class Expression
{
    private readonly string _s;
    private int _at;

    private Expression(string s) => _s = s;

    /// <summary>Null when the text is not such a function.</summary>
    public static Func<double, double>? Compile(string text)
    {
        if (text.Length is 0 or > 200) return null;
        var p = new Expression(text);
        try
        {
            var f = p.Sum();
            return p.Peek() == '\0' ? f : null;
        }
        catch (FormatException) { return null; }
    }

    private char Peek()
    {
        while (_at < _s.Length && char.IsWhiteSpace(_s[_at])) _at++;
        return _at < _s.Length ? _s[_at] : '\0';
    }

    private bool Eat(char c)
    {
        if (Peek() != c) return false;
        _at++;
        return true;
    }

    private Func<double, double> Sum()
    {
        var left = Product();
        while (true)
        {
            var a = left;
            if (Eat('+')) { var b = Product(); left = x => a(x) + b(x); }
            else if (Eat('-')) { var b = Product(); left = x => a(x) - b(x); }
            else return left;
        }
    }

    private Func<double, double> Product()
    {
        var left = Signed();
        while (true)
        {
            var a = left;
            if (Eat('*')) { var b = Signed(); left = x => a(x) * b(x); }
            else if (Eat('/')) { var b = Signed(); left = x => a(x) / b(x); }
            else return left;
        }
    }

    // -x^2 is -(x^2), and 2^-x works.
    private Func<double, double> Signed()
    {
        if (Eat('-')) { var a = Signed(); return x => -a(x); }
        if (Eat('+')) return Signed();
        var bottom = Atom();
        if (!Eat('^')) return bottom;
        var top = Signed();
        return x => Math.Pow(bottom(x), top(x));
    }

    private Func<double, double> Atom()
    {
        if (Eat('(')) return Closed(Sum());
        var c = Peek();
        var from = _at;
        if (char.IsAsciiDigit(c) || c == '.')
        {
            while (_at < _s.Length && (char.IsAsciiDigit(_s[_at]) || _s[_at] == '.')) _at++;
            // 1e-3
            if (_at + 1 < _s.Length && _s[_at] is 'e' or 'E' && (char.IsAsciiDigit(_s[_at + 1]) || _s[_at + 1] is '+' or '-'))
            {
                _at += 2;
                while (_at < _s.Length && char.IsAsciiDigit(_s[_at])) _at++;
            }
            if (!double.TryParse(_s.AsSpan(from, _at - from), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) throw new FormatException();
            return _ => number;
        }
        while (_at < _s.Length && char.IsAsciiLetter(_s[_at])) _at++;
        var name = _s[from.._at].ToLowerInvariant();
        if (name == "x") return x => x;
        if (name == "pi") return _ => Math.PI;
        if (name == "e") return _ => Math.E;
        if (!Eat('(')) throw new FormatException();
        var first = Sum();
        if (name is "min" or "max" or "mod")
        {
            if (!Eat(',')) throw new FormatException();
            var second = Closed(Sum());
            return name switch
            {
                "min" => x => Math.Min(first(x), second(x)),
                "max" => x => Math.Max(first(x), second(x)),
                _ => x => first(x) - second(x) * Math.Floor(first(x) / second(x)),
            };
        }
        Closed(first);
        Func<double, double> g = name switch
        {
            "sin" => Math.Sin, "cos" => Math.Cos, "tan" => Math.Tan, "exp" => Math.Exp, "log" => Math.Log10, "ln" => Math.Log,
            "sqrt" => Math.Sqrt, "abs" => Math.Abs, "step" => v => v < 0 ? 0 : 1,
            _ => throw new FormatException(),
        };
        return x => g(first(x));
    }

    private Func<double, double> Closed(Func<double, double> f) => Eat(')') ? f : throw new FormatException();
}

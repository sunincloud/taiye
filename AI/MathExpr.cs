using System.Globalization;

namespace Taiye.AI;

// Fast, allocation-light recursive-descent math expression compiler & evaluator for interactive plots and calculators.
// Supports implicit multiplication (2x, ax^2, 3sin(x)), constants (pi, e), variables, and standard math functions.
public sealed class MathExpr
{
    private readonly Func<IReadOnlyDictionary<string, double>, double> eval;
    private MathExpr(Func<IReadOnlyDictionary<string, double>, double> eval) => this.eval = eval;

    public double Evaluate(IReadOnlyDictionary<string, double> vars)
    {
        try
        {
            var v = eval(vars);
            return double.IsFinite(v) ? v : double.NaN;
        }
        catch { return double.NaN; }
    }

    public double Evaluate(double x, IReadOnlyDictionary<string, double>? extra = null)
    {
        if (extra == null || extra.Count == 0)
            return Evaluate(new SingleVar("x", x));
        var dict = new Dictionary<string, double>(extra, StringComparer.OrdinalIgnoreCase) { ["x"] = x };
        return Evaluate(dict);
    }

    public static MathExpr? TryParse(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression) || expression.Length > 400) return null;
        try
        {
            var s = expression.Trim();
            // Strip leading "y =" or "f(x) =" if AI includes equation LHS.
            int eq = s.IndexOf('=');
            if (eq > 0 && eq < 12) s = s[(eq + 1)..].Trim();
            s = s.Replace("−", "-").Replace("×", "*").Replace("·", "*").Replace("÷", "/").Replace("π", "pi").Replace("**", "^");
            var parser = new Parser(s);
            var node = parser.ParseExpression();
            parser.SkipWhitespace();
            if (!parser.End) return null;
            return new MathExpr(node);
        }
        catch { return null; }
    }

    private sealed class SingleVar(string key, double value) : IReadOnlyDictionary<string, double>
    {
        public double this[string k] => k.Equals(key, StringComparison.OrdinalIgnoreCase) ? value : throw new KeyNotFoundException();
        public IEnumerable<string> Keys => [key];
        public IEnumerable<double> Values => [value];
        public int Count => 1;
        public bool ContainsKey(string k) => k.Equals(key, StringComparison.OrdinalIgnoreCase);
        public bool TryGetValue(string k, out double v) { if (ContainsKey(k)) { v = value; return true; } v = 0; return false; }
        public IEnumerator<KeyValuePair<string, double>> GetEnumerator() { yield return new(key, value); }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class Parser(string text)
    {
        private int pos;
        public bool End => pos >= text.Length;
        public void SkipWhitespace() { while (pos < text.Length && char.IsWhiteSpace(text[pos])) pos++; }
        private char Peek() { SkipWhitespace(); return pos < text.Length ? text[pos] : '\0'; }

        public Func<IReadOnlyDictionary<string, double>, double> ParseExpression()
        {
            var left = ParseTerm();
            while (true)
            {
                char c = Peek();
                if (c is '+' or '-')
                {
                    pos++;
                    var right = ParseTerm();
                    var l = left;
                    left = c == '+' ? vars => l(vars) + right(vars) : vars => l(vars) - right(vars);
                }
                else break;
            }
            return left;
        }

        private Func<IReadOnlyDictionary<string, double>, double> ParseTerm()
        {
            var left = ParseUnary();
            while (true)
            {
                char c = Peek();
                if (c is '*' or '/')
                {
                    pos++;
                    var right = ParseUnary();
                    var l = left;
                    left = c == '*' ? vars => l(vars) * right(vars) : vars => l(vars) / right(vars);
                }
                else if (c == '(' || char.IsLetter(c))
                {
                    // Implicit multiplication: 2x, 2sin(x), a(x+1), (x+1)(x-1)
                    var right = ParsePower();
                    var l = left;
                    left = vars => l(vars) * right(vars);
                }
                else break;
            }
            return left;
        }

        private Func<IReadOnlyDictionary<string, double>, double> ParseUnary()
        {
            char c = Peek();
            if (c == '+') { pos++; return ParseUnary(); }
            if (c == '-') { pos++; var inner = ParseUnary(); return vars => -inner(vars); }
            return ParsePower();
        }

        private Func<IReadOnlyDictionary<string, double>, double> ParsePower()
        {
            var left = ParsePrimary();
            if (Peek() == '^')
            {
                pos++;
                var right = ParseUnary();
                return vars => Math.Pow(left(vars), right(vars));
            }
            return left;
        }

        private Func<IReadOnlyDictionary<string, double>, double> ParsePrimary()
        {
            SkipWhitespace();
            if (End) throw new FormatException("Unexpected end");
            char c = text[pos];
            if (c == '(')
            {
                pos++;
                var inner = ParseExpression();
                if (Peek() != ')') throw new FormatException("Missing )");
                pos++;
                return inner;
            }
            if (c == '|')
            {
                pos++;
                var inner = ParseExpression();
                if (Peek() != '|') throw new FormatException("Missing |");
                pos++;
                return vars => Math.Abs(inner(vars));
            }
            if (char.IsDigit(c) || c == '.')
            {
                int start = pos;
                while (pos < text.Length && (char.IsDigit(text[pos]) || text[pos] == '.')) pos++;
                if (pos < text.Length && text[pos] is 'e' or 'E' && pos + 1 < text.Length &&
                    (char.IsDigit(text[pos + 1]) || text[pos + 1] is '+' or '-'))
                {
                    pos++;
                    if (text[pos] is '+' or '-') pos++;
                    while (pos < text.Length && char.IsDigit(text[pos])) pos++;
                }
                double val = double.Parse(text[start..pos], CultureInfo.InvariantCulture);
                return _ => val;
            }
            if (char.IsLetter(c) || c == '_')
            {
                int start = pos;
                while (pos < text.Length && (char.IsLetterOrDigit(text[pos]) || text[pos] == '_')) pos++;
                var ident = text[start..pos];
                if (Peek() == '(')
                {
                    pos++;
                    var args = new List<Func<IReadOnlyDictionary<string, double>, double>>();
                    if (Peek() != ')')
                    {
                        args.Add(ParseExpression());
                        while (Peek() == ',') { pos++; args.Add(ParseExpression()); }
                    }
                    if (Peek() != ')') throw new FormatException("Missing )");
                    pos++;
                    return BindFunction(ident, args);
                }
                // Check known multi-letter constants & variables; if unknown multi-letter like "ax" or "kx", split as implicit product.
                return BindIdentifier(ident);
            }
            throw new FormatException($"Unexpected char '{c}'");
        }

        private static Func<IReadOnlyDictionary<string, double>, double> BindIdentifier(string ident)
        {
            var lower = ident.ToLowerInvariant();
            if (lower == "pi") return _ => Math.PI;
            if (lower == "e") return vars => vars.TryGetValue("e", out var v) ? v : Math.E;
            if (lower == "tau") return _ => Math.Tau;
            return vars =>
            {
                if (vars.TryGetValue(ident, out var v)) return v;
                // Fallback: split compact algebraic products like "ax" -> a * x when individual letters exist in vars.
                if (ident.Length is >= 2 and <= 4)
                {
                    double prod = 1;
                    bool all = true;
                    foreach (char ch in ident)
                    {
                        var key = ch.ToString();
                        if (vars.TryGetValue(key, out var part)) prod *= part;
                        else { all = false; break; }
                    }
                    if (all) return prod;
                }
                return double.NaN;
            };
        }

        private static Func<IReadOnlyDictionary<string, double>, double> BindFunction(
            string name, List<Func<IReadOnlyDictionary<string, double>, double>> args)
        {
            var fn = name.ToLowerInvariant();
            if (args.Count == 1)
            {
                var a = args[0];
                return fn switch
                {
                    "sin" => v => Math.Sin(a(v)),
                    "cos" => v => Math.Cos(a(v)),
                    "tan" => v => Math.Tan(a(v)),
                    "asin" or "arcsin" => v => Math.Asin(a(v)),
                    "acos" or "arccos" => v => Math.Acos(a(v)),
                    "atan" or "arctan" => v => Math.Atan(a(v)),
                    "sinh" => v => Math.Sinh(a(v)),
                    "cosh" => v => Math.Cosh(a(v)),
                    "tanh" => v => Math.Tanh(a(v)),
                    "exp" => v => Math.Exp(a(v)),
                    "ln" or "log" => v => Math.Log(a(v)),
                    "log10" or "lg" => v => Math.Log10(a(v)),
                    "log2" => v => Math.Log2(a(v)),
                    "sqrt" => v => Math.Sqrt(a(v)),
                    "cbrt" => v => Math.Cbrt(a(v)),
                    "abs" => v => Math.Abs(a(v)),
                    "floor" => v => Math.Floor(a(v)),
                    "ceil" => v => Math.Ceiling(a(v)),
                    "round" => v => Math.Round(a(v)),
                    "sign" => v => Math.Sign(a(v)),
                    "deg" => v => a(v) * 180.0 / Math.PI,
                    "rad" => v => a(v) * Math.PI / 180.0,
                    _ => throw new FormatException("Unknown function " + name)
                };
            }
            if (args.Count == 2)
            {
                var a = args[0]; var b = args[1];
                return fn switch
                {
                    "pow" => v => Math.Pow(a(v), b(v)),
                    "log" => v => Math.Log(b(v), a(v)),
                    "min" => v => Math.Min(a(v), b(v)),
                    "max" => v => Math.Max(a(v), b(v)),
                    "atan2" => v => Math.Atan2(a(v), b(v)),
                    _ => throw new FormatException("Unknown function " + name)
                };
            }
            throw new FormatException("Unsupported arg count for " + name);
        }
    }
}

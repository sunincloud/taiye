using System.Globalization;
using System.Text.Json;
using AngouriMath;
using AngouriMath.Core;
using AngouriMath.Extensions;

namespace Taiye.AI;

// Deterministic symbolic & numerical math verification tool powered by AngouriMath (MIT).
public static class MathVerifier
{
    public sealed record VerifyOutput(bool Ok, string Operation, string Result, string? Latex = null, string? Numerical = null, string? Error = null);

    public static VerifyOutput Execute(string operation, string expression, string? variable = null, string? extra = null)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return new(false, operation, "", Error: "表达式为空");

        var op = (operation ?? "simplify").Trim().ToLowerInvariant();
        var v = string.IsNullOrWhiteSpace(variable) ? "x" : variable.Trim();
        try
        {
            var normalized = NormalizeInput(expression);
            switch (op)
            {
                case "simplify":
                {
                    Entity expr = normalized;
                    var simplified = expr.Simplify();
                    return new(true, op, simplified.Stringize(), simplified.Latexize(), TryNumerical(simplified));
                }

                case "evaluate" or "eval":
                {
                    Entity expr = normalized;
                    var simplified = expr.Simplify();
                    var num = TryNumerical(simplified) ?? simplified.Stringize();
                    return new(true, op, num, simplified.Latexize(), num);
                }

                case "expand":
                {
                    Entity expr = normalized;
                    var expanded = expr.Expand().Simplify();
                    return new(true, op, expanded.Stringize(), expanded.Latexize(), TryNumerical(expanded));
                }

                case "factor":
                {
                    Entity expr = normalized;
                    var factored = expr.Factorize().Simplify();
                    return new(true, op, factored.Stringize(), factored.Latexize());
                }

                case "solve":
                {
                    Entity expr = normalized;
                    var solved = expr.Solve(v);
                    var simplified = solved.Simplify();
                    return new(true, op, simplified.Stringize(), simplified.Latexize());
                }

                case "differentiate" or "derivative" or "diff":
                {
                    Entity expr = normalized;
                    int order = int.TryParse(extra, out var n) ? Math.Clamp(n, 1, 5) : 1;
                    Entity current = expr;
                    for (int i = 0; i < order; i++)
                        current = current.Differentiate(v).Simplify();
                    return new(true, op, current.Stringize(), current.Latexize(), TryNumerical(current));
                }

                case "integrate" or "integral":
                {
                    // Optional definite integral when extra is "a,b"
                    if (!string.IsNullOrWhiteSpace(extra) && TryParseBounds(extra, out double a, out double b))
                    {
                        double? numeric = TryDefiniteIntegral(normalized, v, a, b);
                        Entity antideriv = ((Entity)normalized).Integrate(v).Simplify();
                        var antiderivText = antideriv.Stringize();
                        string res = numeric is double val
                            ? val.ToString("G12", CultureInfo.InvariantCulture)
                            : antiderivText;
                        return new(true, op, res, antideriv.Latexize(), numeric?.ToString("G12", CultureInfo.InvariantCulture));
                    }
                    Entity expr = normalized;
                    var integral = expr.Integrate(v).Simplify();
                    return new(true, op, integral.Stringize() + " + C", integral.Latexize() + " + C");
                }

                case "limit":
                {
                    Entity expr = normalized;
                    Entity approach = string.IsNullOrWhiteSpace(extra) ? "0" : NormalizeInput(extra);
                    var lim = expr.Limit(v, approach).Simplify();
                    return new(true, op, lim.Stringize(), lim.Latexize(), TryNumerical(lim));
                }

                case "verify_equality" or "equal" or "check":
                {
                    string lhsText, rhsText;
                    if (!string.IsNullOrWhiteSpace(extra))
                    {
                        lhsText = normalized;
                        rhsText = NormalizeInput(extra);
                    }
                    else
                    {
                        var parts = normalized.Split('=', 2);
                        if (parts.Length != 2)
                            return new(false, op, "", Error: "verify_equality 需要等式（a = b）或提供 extra 参数");
                        lhsText = parts[0].Trim();
                        rhsText = parts[1].Trim();
                    }
                    Entity diff = ((Entity)$"({lhsText}) - ({rhsText})").Simplify();
                    bool symbolicEqual = diff == 0 || diff.Stringize() == "0";
                    if (!symbolicEqual && TryNumerical(diff) is { } numStr &&
                        double.TryParse(numStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) &&
                        Math.Abs(d) < 1e-9)
                    {
                        symbolicEqual = true;
                    }
                    return new(true, op, symbolicEqual ? "EQUAL (恒等成立)" : $"NOT_EQUAL (差值 = {diff.Stringize()})", diff.Latexize());
                }

                default:
                    return new(false, op, "", Error: $"不支持的运算类型：{op}。支持 simplify, evaluate, expand, factor, solve, differentiate, integrate, limit, verify_equality。");
            }
        }
        catch (Exception ex)
        {
            return new(false, op, "", Error: $"数学解析或验算失败：{ex.Message}");
        }
    }

    public static string ExecuteToolJson(string argumentsJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            var root = doc.RootElement;
            string op = root.TryGetProperty("operation", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString()! : "simplify";
            string expr = root.TryGetProperty("expression", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString()! : "";
            string? varName = root.TryGetProperty("variable", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            string? extra = root.TryGetProperty("extra", out var ex) && ex.ValueKind == JsonValueKind.String ? ex.GetString() : null;
            var res = Execute(op, expr, varName, extra);
            return JsonSerializer.Serialize(new
            {
                ok = res.Ok,
                operation = res.Operation,
                result = res.Result,
                latex = res.Latex,
                numerical = res.Numerical,
                error = res.Error
            });
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { ok = false, error = "参数 JSON 无效：" + ex.Message });
        }
    }

    private static string NormalizeInput(string s) => s.Trim()
        .Replace("−", "-")
        .Replace("×", "*")
        .Replace("÷", "/")
        .Replace("π", "pi")
        .Replace("∞", "+oo");

    private static string? TryNumerical(Entity entity)
    {
        try
        {
            if (!entity.EvaluableNumerical) return null;
            var complex = entity.EvalNumerical();
            if (Math.Abs((double)complex.ImaginaryPart) < 1e-12)
                return ((double)complex.RealPart).ToString("G12", CultureInfo.InvariantCulture);
            return complex.Stringize();
        }
        catch { return null; }
    }

    private static bool TryParseBounds(string text, out double a, out double b)
    {
        a = b = 0;
        var parts = text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return false;
        return TryEvalScalar(parts[0], out a) && TryEvalScalar(parts[1], out b);
    }

    private static bool TryEvalScalar(string s, out double value)
    {
        value = 0;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return true;
        try
        {
            Entity e = NormalizeInput(s);
            if (!e.EvaluableNumerical) return false;
            var c = e.EvalNumerical();
            if (Math.Abs((double)c.ImaginaryPart) > 1e-12) return false;
            value = (double)c.RealPart;
            return double.IsFinite(value);
        }
        catch { return false; }
    }

    private static double? TryDefiniteIntegral(string expression, string variable, double a, double b)
    {
        try
        {
            Entity expr = expression;
            var fn = expr.Compile<double, double>(variable);
            // Composite Simpson's rule (n = 400 intervals) for high-accuracy finite integrals.
            const int n = 400;
            double h = (b - a) / n;
            double sum = fn(a) + fn(b);
            if (!double.IsFinite(sum)) return null;
            for (int i = 1; i < n; i++)
            {
                double y = fn(a + i * h);
                if (!double.IsFinite(y)) return null;
                sum += (i % 2 == 0 ? 2.0 : 4.0) * y;
            }
            double result = sum * h / 3.0;
            return double.IsFinite(result) ? result : null;
        }
        catch { return null; }
    }
}

using System.Globalization;
using System.Text.RegularExpressions;

namespace GeminiTaskbar.Services;

public enum QuickPreviewKind
{
    None,
    Math,
    UnitConversion,
    Url,
    LocalCommand,
    LocalStatus,
    LocalUnrecognized
}

public sealed record QuickPreviewResult(
    QuickPreviewKind Kind,
    string PrimaryText,
    string SecondaryHint,
    string CopyText,
    string? SuggestedPrompt = null,
    string? SecondaryActionLabel = null,
    string? SecondarySuggestedPrompt = null,
    int AutoExecuteDelayMs = 0,
    bool IsErrorStatus = false);

public static class QuickEvaluatorService
{
    private const int MaxExpressionLength = 256;
    private const int MaxRecursionDepth = 64;

    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly Regex WwwDomainRegex = new(
        @"^www\.[a-zA-Z0-9-]+(\.[a-zA-Z0-9-]+)+([/?#][^\s]*)?$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex UnitConversionRegex = new(
        @"^\s*(?<value>-?\d+(?:[.,]\d+)?)\s*(?<from>°?[a-zA-ZğüşıöçĞÜŞİÖÇ]+)(?:\s*(?:->|=>|=)\s*|\s+(?:to|in|olarak|kaç)\s+|\s+(?!(?:to|in|olarak|kaç)\s*$))(?<to>°?[a-zA-ZğüşıöçĞÜŞİÖÇ]+)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex PercentOfEnglishRegex = new(
        @"^\s*(?<pct>-?\d+(?:[.,]\d+)?)\s*%\s*of\s*(?<base>-?\d+(?:[.,]\d+)?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex PercentOfTurkishRegex = new(
        @"^\s*(?<base>-?\d+(?:[.,]\d+)?)\s*['’]?(?:n?[iıuü]n)\s*%\s*(?<pct>-?\d+(?:[.,]\d+)?)\s*(?:['’]?s?[iıuü])?\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private enum UnitCategory
    {
        Length,
        Mass,
        Temperature,
        Data,
        Time
    }

    private readonly record struct UnitDefinition(
        UnitCategory Category,
        string CanonicalName,
        double ToBaseFactor);

    private static readonly Dictionary<string, UnitDefinition> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        // Length (base: meters)
        ["mm"] = new(UnitCategory.Length, "mm", 0.001),
        ["cm"] = new(UnitCategory.Length, "cm", 0.01),
        ["m"] = new(UnitCategory.Length, "m", 1.0),
        ["km"] = new(UnitCategory.Length, "km", 1000.0),
        ["in"] = new(UnitCategory.Length, "in", 0.0254),
        ["ft"] = new(UnitCategory.Length, "ft", 0.3048),
        ["yd"] = new(UnitCategory.Length, "yd", 0.9144),
        ["mi"] = new(UnitCategory.Length, "mi", 1609.344),

        // Mass (base: grams)
        ["mg"] = new(UnitCategory.Mass, "mg", 0.001),
        ["g"] = new(UnitCategory.Mass, "g", 1.0),
        ["kg"] = new(UnitCategory.Mass, "kg", 1000.0),
        ["t"] = new(UnitCategory.Mass, "t", 1_000_000.0),
        ["oz"] = new(UnitCategory.Mass, "oz", 28.349523125),
        ["lb"] = new(UnitCategory.Mass, "lb", 453.59237),

        // Temperature (handled via explicit conversion)
        ["c"] = new(UnitCategory.Temperature, "°C", 1.0),
        ["°c"] = new(UnitCategory.Temperature, "°C", 1.0),
        ["f"] = new(UnitCategory.Temperature, "°F", 1.0),
        ["°f"] = new(UnitCategory.Temperature, "°F", 1.0),
        ["k"] = new(UnitCategory.Temperature, "K", 1.0),

        // Data (base: bytes, binary 1024-based)
        ["b"] = new(UnitCategory.Data, "B", 1.0),
        ["kb"] = new(UnitCategory.Data, "KB", 1024.0),
        ["mb"] = new(UnitCategory.Data, "MB", 1024.0 * 1024.0),
        ["gb"] = new(UnitCategory.Data, "GB", 1024.0 * 1024.0 * 1024.0),
        ["tb"] = new(UnitCategory.Data, "TB", 1024.0 * 1024.0 * 1024.0 * 1024.0),

        // Time (base: seconds)
        ["s"] = new(UnitCategory.Time, "sn", 1.0),
        ["sn"] = new(UnitCategory.Time, "sn", 1.0),
        ["min"] = new(UnitCategory.Time, "dk", 60.0),
        ["dk"] = new(UnitCategory.Time, "dk", 60.0),
        ["h"] = new(UnitCategory.Time, "saat", 3600.0),
        ["hr"] = new(UnitCategory.Time, "saat", 3600.0),
        ["saat"] = new(UnitCategory.Time, "saat", 3600.0),
        ["day"] = new(UnitCategory.Time, "gün", 86400.0),
        ["gün"] = new(UnitCategory.Time, "gün", 86400.0),
        ["gun"] = new(UnitCategory.Time, "gün", 86400.0)
    };

    public static QuickPreviewResult? TryEvaluate(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return null;
        }

        string trimmed = input.Trim();
        if (trimmed.Length < 2)
        {
            return null;
        }

        // 1) URL detection
        QuickPreviewResult? urlResult = TryEvaluateUrl(trimmed);
        if (urlResult is not null)
        {
            return urlResult;
        }

        // 2) Unit conversions
        QuickPreviewResult? unitResult = TryEvaluateUnitConversion(trimmed);
        if (unitResult is not null)
        {
            return unitResult;
        }

        // 3) Safe recursive-descent math expression evaluator
        return TryEvaluateMath(trimmed);
    }

    private static QuickPreviewResult? TryEvaluateUrl(string trimmed)
    {
        if (trimmed.Any(char.IsWhiteSpace))
        {
            return null;
        }

        string? normalizedUrl = null;
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            normalizedUrl = trimmed;
        }
        else if (WwwDomainRegex.IsMatch(trimmed))
        {
            normalizedUrl = "https://" + trimmed;
        }

        if (normalizedUrl is null)
        {
            return null;
        }

        if (!Uri.TryCreate(normalizedUrl, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrWhiteSpace(uri.Host) ||
            (!uri.Host.Contains('.') && !uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        string hostName = uri.Host;
        return new QuickPreviewResult(
            Kind: QuickPreviewKind.Url,
            PrimaryText: "Bağlantı algılandı",
            SecondaryHint: hostName,
            CopyText: normalizedUrl,
            SuggestedPrompt: $"Şu bağlantıyı özetle: {normalizedUrl}",
            SecondaryActionLabel: "Türkçeye çevir",
            SecondarySuggestedPrompt: $"Şu bağlantının içeriğini Türkçeye çevir ve özetle: {normalizedUrl}");
    }

    private static QuickPreviewResult? TryEvaluateUnitConversion(string trimmed)
    {
        Match match = UnitConversionRegex.Match(trimmed);
        if (!match.Success)
        {
            return null;
        }

        string rawValue = match.Groups["value"].Value;
        string fromKey = match.Groups["from"].Value;
        string toKey = match.Groups["to"].Value;

        if (!TryParseLocalizedDouble(rawValue, out double value))
        {
            return null;
        }

        if (!Units.TryGetValue(fromKey, out UnitDefinition fromUnit) ||
            !Units.TryGetValue(toKey, out UnitDefinition toUnit))
        {
            return null;
        }

        if (fromUnit.Category != toUnit.Category)
        {
            return null;
        }

        if (string.Equals(fromUnit.CanonicalName, toUnit.CanonicalName, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        double converted = fromUnit.Category == UnitCategory.Temperature
            ? ConvertTemperature(value, fromUnit.CanonicalName, toUnit.CanonicalName)
            : value * fromUnit.ToBaseFactor / toUnit.ToBaseFactor;

        if (!double.IsFinite(converted))
        {
            return null;
        }

        converted = NormalizeZero(converted);
        string formatted = converted.ToString("#,##0.####", TurkishCulture);

        return new QuickPreviewResult(
            Kind: QuickPreviewKind.UnitConversion,
            PrimaryText: $"= {formatted} {toUnit.CanonicalName}",
            SecondaryHint: "Kopyalamak için tıkla",
            CopyText: formatted);
    }

    private static double ConvertTemperature(double value, string fromCanonical, string toCanonical)
    {
        double celsius = fromCanonical switch
        {
            "°C" => value,
            "°F" => (value - 32.0) * 5.0 / 9.0,
            "K" => value - 273.15,
            _ => double.NaN
        };

        return toCanonical switch
        {
            "°C" => celsius,
            "°F" => (celsius * 9.0 / 5.0) + 32.0,
            "K" => celsius + 273.15,
            _ => double.NaN
        };
    }

    private static QuickPreviewResult? TryEvaluateMath(string trimmed)
    {
        if (trimmed.Length > MaxExpressionLength)
        {
            return null;
        }

        // Check percentage phrases: "15% of 800" or "800'ün %15'i"
        Match enPctMatch = PercentOfEnglishRegex.Match(trimmed);
        if (enPctMatch.Success &&
            TryParseLocalizedDouble(enPctMatch.Groups["pct"].Value, out double enPct) &&
            TryParseLocalizedDouble(enPctMatch.Groups["base"].Value, out double enBase))
        {
            return CreateMathResult((enPct / 100.0) * enBase);
        }

        Match trPctMatch = PercentOfTurkishRegex.Match(trimmed);
        if (trPctMatch.Success &&
            TryParseLocalizedDouble(trPctMatch.Groups["base"].Value, out double trBase) &&
            TryParseLocalizedDouble(trPctMatch.Groups["pct"].Value, out double trPct))
        {
            return CreateMathResult(trBase * (trPct / 100.0));
        }

        var parser = new MathExpressionParser(trimmed);
        if (!parser.TryParse(out double result) || !parser.HasMathOperator)
        {
            return null;
        }

        return CreateMathResult(result);
    }

    private static QuickPreviewResult? CreateMathResult(double value)
    {
        if (!double.IsFinite(value))
        {
            return null;
        }

        value = NormalizeZero(value);
        if (Math.Abs(value) > 1e15)
        {
            return null;
        }

        string formatted;
        string rawCopyValue;
        if (value != 0.0 && Math.Abs(value) < 0.000001)
        {
            formatted = value.ToString("0.##########", TurkishCulture);
            rawCopyValue = value.ToString("0.##########", CultureInfo.InvariantCulture);
            if (formatted == "0" || formatted == "-0")
            {
                formatted = value.ToString("G6", TurkishCulture);
                rawCopyValue = value.ToString("G6", CultureInfo.InvariantCulture);
            }
        }
        else
        {
            formatted = value.ToString("#,##0.######", TurkishCulture);
            rawCopyValue = value.ToString("0.######", CultureInfo.InvariantCulture);
        }

        return new QuickPreviewResult(
            Kind: QuickPreviewKind.Math,
            PrimaryText: $"= {formatted}",
            SecondaryHint: "Sonucu kopyalamak için tıkla • Enter: Yapay zekaya sor",
            CopyText: rawCopyValue);
    }

    private static bool TryParseLocalizedDouble(string text, out double value)
    {
        string normalized = text.Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
               && double.IsFinite(value);
    }

    private static double NormalizeZero(double value) =>
        Math.Abs(value) < 1e-12 ? 0.0 : value;

    private sealed class MathExpressionParser
    {
        private readonly string _input;
        private int _pos;
        private int _depth;

        public bool HasMathOperator { get; private set; }

        public MathExpressionParser(string input)
        {
            _input = input;
        }

        public bool TryParse(out double value)
        {
            value = 0;
            try
            {
                value = ParseAdditive();
                SkipWhitespace();
                if (_pos != _input.Length || !double.IsFinite(value))
                {
                    return false;
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        private double ParseAdditive()
        {
            double left = ParseMultiplicative();

            while (true)
            {
                SkipWhitespace();
                char ch = Current;
                if (ch is '+' or '-')
                {
                    _pos++;
                    HasMathOperator = true;
                    double right = ParseMultiplicative();
                    left = ch == '+' ? left + right : left - right;
                }
                else
                {
                    break;
                }
            }

            return left;
        }

        private double ParseMultiplicative()
        {
            double left = ParseUnary();

            while (true)
            {
                SkipWhitespace();
                char ch = Current;
                if (ch is '*' or '×' or '/' or '÷')
                {
                    _pos++;
                    HasMathOperator = true;
                    double right = ParseUnary();
                    if (ch is '*' or '×')
                    {
                        left *= right;
                    }
                    else
                    {
                        if (right == 0.0)
                        {
                            return double.NaN;
                        }

                        left /= right;
                    }
                }
                else if (ch == '%' && IsBinaryModuloAhead())
                {
                    _pos++;
                    HasMathOperator = true;
                    double right = ParseUnary();
                    if (right == 0.0)
                    {
                        return double.NaN;
                    }

                    left %= right;
                }
                else
                {
                    break;
                }
            }

            return left;
        }

        private double ParseUnary()
        {
            SkipWhitespace();
            if (Current == '+')
            {
                _pos++;
                HasMathOperator = true;
                return ParseUnary();
            }

            if (Current == '-')
            {
                _pos++;
                HasMathOperator = true;
                return -ParseUnary();
            }

            return ParsePower();
        }

        private double ParsePower()
        {
            double baseValue = ParsePostfix();
            SkipWhitespace();
            if (Current == '^')
            {
                _pos++;
                HasMathOperator = true;
                double exponent = ParseUnary();
                return Math.Pow(baseValue, exponent);
            }

            return baseValue;
        }

        private double ParsePostfix()
        {
            double value = ParsePrimary();

            while (true)
            {
                SkipWhitespace();
                if (Current == '%' && !IsBinaryModuloAhead())
                {
                    _pos++;
                    HasMathOperator = true;
                    value /= 100.0;
                }
                else
                {
                    break;
                }
            }

            return value;
        }

        private double ParsePrimary()
        {
            EnterDepth();
            try
            {
                SkipWhitespace();
                char ch = Current;

                if (ch == '(')
                {
                    _pos++;
                    HasMathOperator = true;
                    double inner = ParseAdditive();
                    SkipWhitespace();
                    if (Current != ')')
                    {
                        throw new FormatException("Missing closing parenthesis.");
                    }

                    _pos++;
                    return inner;
                }

                if (ch == 'π')
                {
                    _pos++;
                    return Math.PI;
                }

                if (char.IsLetter(ch))
                {
                    string ident = ReadIdentifier();
                    if (ident.Equals("pi", StringComparison.OrdinalIgnoreCase))
                    {
                        return Math.PI;
                    }

                    if (ident.Equals("sqrt", StringComparison.OrdinalIgnoreCase))
                    {
                        SkipWhitespace();
                        if (Current != '(')
                        {
                            throw new FormatException("Expected '(' after sqrt.");
                        }

                        _pos++;
                        HasMathOperator = true;
                        double arg = ParseAdditive();
                        SkipWhitespace();
                        if (Current != ')')
                        {
                            throw new FormatException("Missing ')' for sqrt.");
                        }

                        _pos++;
                        return arg < 0 ? double.NaN : Math.Sqrt(arg);
                    }

                    throw new FormatException($"Unknown identifier: {ident}");
                }

                if (char.IsDigit(ch) || ch is '.' or ',')
                {
                    return ReadNumber();
                }

                throw new FormatException($"Unexpected character: {ch}");
            }
            finally
            {
                _depth--;
            }
        }

        private bool IsBinaryModuloAhead()
        {
            int idx = _pos + 1;
            while (idx < _input.Length && char.IsWhiteSpace(_input[idx]))
            {
                idx++;
            }

            if (idx >= _input.Length)
            {
                return false;
            }

            char next = _input[idx];
            if (next is '-' or '+')
            {
                idx++;
                while (idx < _input.Length && char.IsWhiteSpace(_input[idx]))
                {
                    idx++;
                }

                if (idx >= _input.Length)
                {
                    return false;
                }

                next = _input[idx];
            }

            return char.IsDigit(next) || next is '.' or ',' or '(' or 'π' || char.IsLetter(next);
        }

        private string ReadIdentifier()
        {
            int start = _pos;
            while (_pos < _input.Length && char.IsLetter(_input[_pos]))
            {
                _pos++;
            }

            return _input[start.._pos];
        }

        private double ReadNumber()
        {
            int start = _pos;
            bool hasDigits = false;

            while (_pos < _input.Length)
            {
                char ch = _input[_pos];
                if (char.IsDigit(ch) || ch is '.' or ',')
                {
                    if (char.IsDigit(ch)) hasDigits = true;
                    _pos++;
                }
                else
                {
                    break;
                }
            }

            if (!hasDigits)
            {
                throw new FormatException("Invalid number.");
            }

            string raw = NormalizeLocalizedNumericToken(_input[start.._pos]);
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
            {
                throw new FormatException("Number parse error.");
            }

            return number;
        }

        private static string NormalizeLocalizedNumericToken(string token)
        {
            int dotCount = token.Count(static c => c == '.');
            int commaCount = token.Count(static c => c == ',');

            if (dotCount > 0 && commaCount > 0)
            {
                // Determine decimal separator by whichever appears last (e.g. "1.000,5" vs "1,000.5").
                int lastDot = token.LastIndexOf('.');
                int lastComma = token.LastIndexOf(',');
                return lastComma > lastDot
                    ? token.Replace(".", string.Empty).Replace(',', '.')
                    : token.Replace(",", string.Empty);
            }

            if (dotCount > 0)
            {
                // Treat dot(s) as thousands separators when strictly formatted as groups of 3 digits with non-zero lead (e.g. "1.000", "1.234.567", never "0.001").
                string[] parts = token.Split('.');
                bool isThousands = parts.Length >= 2
                    && parts[0].Length is >= 1 and <= 3
                    && parts[0][0] != '0'
                    && parts.Skip(1).All(static p => p.Length == 3);
                return isThousands ? string.Concat(parts) : token;
            }

            if (commaCount > 0)
            {
                string[] parts = token.Split(',');
                bool isThousands = parts.Length >= 2
                    && parts[0].Length is >= 1 and <= 3
                    && parts[0][0] != '0'
                    && parts.Skip(1).All(static p => p.Length == 3);
                return isThousands ? string.Concat(parts) : token.Replace(',', '.');
            }

            return token;
        }

        private void SkipWhitespace()
        {
            while (_pos < _input.Length && char.IsWhiteSpace(_input[_pos]))
            {
                _pos++;
            }
        }

        private void EnterDepth()
        {
            if (++_depth > MaxRecursionDepth)
            {
                throw new InvalidOperationException("Expression nested too deeply.");
            }
        }

        private char Current => _pos < _input.Length ? _input[_pos] : '\0';
    }
}

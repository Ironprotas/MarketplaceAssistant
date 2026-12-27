using System.Globalization;
using System.Text;

namespace MarketplaceAssistant;

public static class DisplayFormat
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    public const string Ruble = "\u20BD";
    public const string Minus = "\u2212";

    public static string OneDecimal(decimal value) =>
        Math.Round(value, 1, MidpointRounding.AwayFromZero).ToString("0.0", Ru);

    public static string Money(decimal value)
    {
        var rounded = Math.Round(value, 0, MidpointRounding.AwayFromZero);
        var sign = rounded > 0 ? "+" : rounded < 0 ? Minus : "";
        return $"{sign}{Math.Abs(rounded).ToString("#,0", Ru)} {Ruble}";
    }

    public static string MoneyPlain(decimal value) =>
        Math.Round(value, 0, MidpointRounding.AwayFromZero).ToString("#,0", Ru) + " " + Ruble;

    public static string MoneyOrNone(decimal? value) =>
        value is null ? "нет оценки" : Money(value.Value);

    public static string PercentOrNone(decimal? value) =>
        value is null ? "нет оценки" : OneDecimal(value.Value) + "%";

    public static string DaysOrNone(decimal? value) =>
        value is null ? "нет оценки" : OneDecimal(value.Value);

    public static string SignedPercentOrNone(decimal? value)
    {
        if (value is null)
        {
            return "нет сравнения";
        }

        var rounded = Math.Round(value.Value, 1, MidpointRounding.AwayFromZero);
        var sign = rounded > 0 ? "+" : rounded < 0 ? Minus : "";
        return sign + Math.Abs(rounded).ToString("0.0", Ru) + "%";
    }

    public static string ShortName(string name, int max = 28)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length <= max)
        {
            return name;
        }

        return name[..(max - 1)] + "\u2026";
    }

    public static Encoding Utf8 { get; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
}

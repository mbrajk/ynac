using System.Globalization;

namespace ynac.Scripting;

internal static class Dates
{
    public const string Format = "yyyy-MM-dd";

    public static DateOnly Today() => DateOnly.FromDateTime(DateTime.Now);

    public static DateOnly Parse(string text)
    {
        if (!DateOnly.TryParseExact(text?.Trim(), Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw new ScriptException($"'{text}' is not a valid date (expected {Format})");
        }

        return date;
    }

    public static DateOnly ParseOrToday(string? text) => string.IsNullOrWhiteSpace(text) ? Today() : Parse(text);

    public static string ToText(DateOnly date) => date.ToString(Format, CultureInfo.InvariantCulture);
}

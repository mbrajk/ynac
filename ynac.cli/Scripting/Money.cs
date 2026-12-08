using System.Globalization;

namespace ynac.Scripting;

/// <summary>
/// Conversions between currency amounts as typed by a user or script ("1,234.56", "-12.5")
/// and YNAB milliunits. All scripting logic works in milliunits (long) so no rounding creeps in.
/// </summary>
internal static class Money
{
    public static long ParseToMilliunits(string text)
    {
        if (!TryParseToMilliunits(text, out var milliunits))
        {
            throw new ScriptException($"'{text}' is not a valid amount (use e.g. 1234.56 or -12.50, at most 3 decimals)");
        }

        return milliunits;
    }

    public static bool TryParseToMilliunits(string? text, out long milliunits)
    {
        milliunits = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var cleaned = text.Trim().Replace("$", string.Empty).Replace(",", string.Empty).Replace("_", string.Empty);
        if (!decimal.TryParse(cleaned, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
        {
            return false;
        }

        var scaled = amount * 1000m;
        if (scaled != decimal.Truncate(scaled))
        {
            return false;
        }

        milliunits = (long)scaled;
        return true;
    }

    public static long ToMilliunits(decimal apiMilliunits) => (long)decimal.Round(apiMilliunits);

    public static decimal ToCurrency(long milliunits) => milliunits / 1000m;

    /// <summary>Formats milliunits as a plain number with thousands separators, e.g. -1,234.56.</summary>
    public static string Format(long milliunits)
    {
        var format = milliunits % 10 == 0 ? "#,##0.00" : "#,##0.000";
        return ToCurrency(milliunits).ToString(format, CultureInfo.InvariantCulture);
    }

    /// <summary>Formats a delta with an explicit sign, e.g. +12.00 / -3.50.</summary>
    public static string FormatSigned(long milliunits) => milliunits > 0 ? "+" + Format(milliunits) : Format(milliunits);
}

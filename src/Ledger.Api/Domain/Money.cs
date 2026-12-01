using System.Globalization;

namespace Ledger.Api.Domain;

/// <summary>
/// Conversions between API decimals and stored minor units.
/// Every supported currency is treated as having two decimal places.
/// </summary>
public static class Money
{
    public const int Scale = 100;

    public static long ToMinor(decimal amount) =>
        (long)decimal.Round(amount * Scale, 0, MidpointRounding.ToEven);

    public static decimal FromMinor(long minor) => minor / (decimal)Scale;

    /// <summary>True when the amount has at most two decimal places.</summary>
    public static bool HasValidScale(decimal amount) => decimal.Round(amount, 2) == amount;

    public static string Format(long minor) =>
        FromMinor(minor).ToString("0.00", CultureInfo.InvariantCulture);
}

using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Ledger.Api.Domain;

/// <summary>A calendar month written as "yyyy-MM" in the API.</summary>
public readonly record struct YearMonth(int Year, int Month) : IComparable<YearMonth>
{
    public DateOnly FirstDay => new(Year, Month, 1);
    public DateOnly LastDay => FirstDay.AddMonths(1).AddDays(-1);
    public YearMonth Next => FromDate(FirstDay.AddMonths(1));

    public static YearMonth FromDate(DateOnly date) => new(date.Year, date.Month);

    public static bool TryParse([NotNullWhen(true)] string? value, out YearMonth result)
    {
        result = default;
        if (value is null ||
            !DateOnly.TryParseExact(value, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            return false;
        }
        result = FromDate(date);
        return true;
    }

    public static YearMonth Parse(string value) =>
        TryParse(value, out var result) ? result : throw new FormatException($"'{value}' is not a yyyy-MM month.");

    public int CompareTo(YearMonth other) => FirstDay.CompareTo(other.FirstDay);

    public static bool operator <(YearMonth left, YearMonth right) => left.CompareTo(right) < 0;
    public static bool operator >(YearMonth left, YearMonth right) => left.CompareTo(right) > 0;
    public static bool operator <=(YearMonth left, YearMonth right) => left.CompareTo(right) <= 0;
    public static bool operator >=(YearMonth left, YearMonth right) => left.CompareTo(right) >= 0;

    public override string ToString() => FirstDay.ToString("yyyy-MM", CultureInfo.InvariantCulture);
}

using Ledger.Api.Contracts;
using Ledger.Api.Domain;
using Ledger.Api.Endpoints;

namespace Ledger.Api.Tests;

public sealed class MoneyTests
{
    [Theory]
    [InlineData("0", 0L)]
    [InlineData("12.34", 1234L)]
    [InlineData("-5.5", -550L)]
    [InlineData("1000000000", 100000000000L)]
    public void Converts_to_and_from_minor_units(string amount, long minor)
    {
        var value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(minor, Money.ToMinor(value));
        Assert.Equal(value, Money.FromMinor(minor));
    }

    [Fact]
    public void Validates_scale_and_formats()
    {
        Assert.True(Money.HasValidScale(1.23m));
        Assert.False(Money.HasValidScale(1.234m));
        Assert.Equal("-0.05", Money.Format(-5));
    }
}

public sealed class YearMonthTests
{
    [Fact]
    public void Parses_and_navigates_months()
    {
        Assert.True(YearMonth.TryParse("2026-12", out var december));
        Assert.Equal(new DateOnly(2026, 12, 31), december.LastDay);
        Assert.Equal("2027-01", december.Next.ToString());
        Assert.True(december > new YearMonth(2026, 11));
        Assert.Equal(new DateOnly(2024, 2, 29), new YearMonth(2024, 2).LastDay);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026-13")]
    [InlineData("2026-1")]
    [InlineData("26-01")]
    public void Rejects_invalid_months(string? value)
    {
        Assert.False(YearMonth.TryParse(value, out _));
        if (value is not null)
        {
            Assert.Throws<FormatException>(() => YearMonth.Parse(value));
        }
    }
}

public sealed class CsvTests
{
    [Theory]
    [InlineData(null, "")]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("line\nbreak", "\"line\nbreak\"")]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData("-2", "'-2")]
    public void Escapes_fields(string? input, string expected) => Assert.Equal(expected, Csv.Escape(input));
}

public sealed class BudgetStateTests
{
    [Theory]
    [InlineData(0, 100, BudgetState.Ok)]
    [InlineData(79, 100, BudgetState.Ok)]
    [InlineData(80, 100, BudgetState.Warning)]
    [InlineData(100, 100, BudgetState.Warning)]
    [InlineData(101, 100, BudgetState.Over)]
    public void Classifies_spending(long spent, long limit, BudgetState expected) =>
        Assert.Equal(expected, BudgetEndpoints.StateFor(spent, limit, 0.8m));
}

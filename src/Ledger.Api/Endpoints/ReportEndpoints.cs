using System.Globalization;
using System.Text;
using Ledger.Api.Contracts;
using Ledger.Api.Data;
using Ledger.Api.Domain;
using Ledger.Api.Services;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Api.Endpoints;

public static class ReportEndpoints
{
    /// <summary>Upper bound for month ranges, to keep matrix reports small.</summary>
    public const int MaxMonths = 36;

    private const string Uncategorised = "Uncategorised";

    public static RouteGroupBuilder MapReportEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/reports").WithTags("Reports");

        group.MapGet("/monthly", MonthlyAsync)
            .WithSummary("Income, expenses and net per month")
            .WithDescription("from/to are yyyy-MM (inclusive, max 36 months). Defaults: the last 6 months, default currency.");
        group.MapGet("/categories", CategoriesAsync)
            .WithSummary("Totals per category for a date range")
            .WithDescription("from/to are yyyy-MM-dd (default: the current month). type defaults to Expense.");
        group.MapGet("/category-months", CategoryMonthsAsync)
            .WithSummary("Spending per category per month (matrix)");
        group.MapGet("/category-months.csv", CategoryMonthsCsvAsync)
            .WithSummary("Spending per category per month as CSV")
            .Produces<string>(StatusCodes.Status200OK, "text/csv");

        return group;
    }

    private static bool TryResolveMonths(
        string? from, string? to, TimeProvider clock, out YearMonth start, out YearMonth end, out ValidationProblem? problem)
    {
        problem = null;
        var current = YearMonth.FromDate(DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
        end = current;
        start = YearMonth.FromDate(current.FirstDay.AddMonths(-5));

        if (to is not null && !YearMonth.TryParse(to, out end))
        {
            problem = Problems.Validation("To", "to must be formatted as yyyy-MM.");
            return false;
        }
        if (from is not null && !YearMonth.TryParse(from, out start))
        {
            problem = Problems.Validation("From", "from must be formatted as yyyy-MM.");
            return false;
        }
        if (from is null && to is not null)
        {
            start = YearMonth.FromDate(end.FirstDay.AddMonths(-5));
        }
        if (start > end)
        {
            problem = Problems.Validation("From", "from must be on or before to.");
            return false;
        }
        if (MonthsBetween(start, end).Count > MaxMonths)
        {
            problem = Problems.Validation("To", $"The range can span at most {MaxMonths} months.");
            return false;
        }
        return true;
    }

    private static List<YearMonth> MonthsBetween(YearMonth start, YearMonth end)
    {
        var months = new List<YearMonth>();
        for (var m = start; m <= end && months.Count <= MaxMonths; m = m.Next)
        {
            months.Add(m);
        }
        return months;
    }

    private static string ResolveCurrency(string? currency, SpendingService spending) =>
        string.IsNullOrWhiteSpace(currency) ? spending.DefaultCurrency : currency.Trim().ToUpperInvariant();

    private static async Task<Results<Ok<MonthlyReport>, ValidationProblem>> MonthlyAsync(
        SpendingService spending, TimeProvider clock, string? from, string? to, string? currency, CancellationToken ct)
    {
        if (!TryResolveMonths(from, to, clock, out var start, out var end, out var problem))
        {
            return problem!;
        }
        var cur = ResolveCurrency(currency, spending);
        var buckets = await spending.GetBucketsAsync(start.FirstDay, end.LastDay, cur, ct);

        var months = MonthsBetween(start, end)
            .Select(m =>
            {
                var income = buckets.Where(b => b.Month == m && b.Type == TransactionType.Income).Sum(b => b.AmountMinor);
                var expenses = buckets.Where(b => b.Month == m && b.Type == TransactionType.Expense).Sum(b => b.AmountMinor);
                return new MonthlySummary(m.ToString(), Money.FromMinor(income), Money.FromMinor(expenses), Money.FromMinor(income - expenses));
            })
            .ToList();

        var totalIncome = months.Sum(m => m.Income);
        var totalExpenses = months.Sum(m => m.Expenses);
        return TypedResults.Ok(new MonthlyReport(cur, start.ToString(), end.ToString(), months, totalIncome, totalExpenses, totalIncome - totalExpenses));
    }

    private static async Task<Results<Ok<CategoryReport>, ValidationProblem>> CategoriesAsync(
        LedgerDbContext db,
        SpendingService spending,
        TimeProvider clock,
        DateOnly? from,
        DateOnly? to,
        string? currency,
        TransactionType? type,
        CancellationToken ct)
    {
        var kind = type ?? TransactionType.Expense;
        var current = YearMonth.FromDate(DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
        var start = from ?? current.FirstDay;
        var end = to ?? current.LastDay;
        if (start > end)
        {
            return Problems.Validation("From", "from must be on or before to.");
        }

        var cur = ResolveCurrency(currency, spending);
        var buckets = (await spending.GetBucketsAsync(start, end, cur, ct)).Where(b => b.Type == kind).ToList();
        var names = await CategoryNamesAsync(db, ct);
        var total = buckets.Sum(b => b.AmountMinor);

        var categories = buckets
            .GroupBy(b => b.CategoryId)
            .Select(g =>
            {
                var amount = g.Sum(b => b.AmountMinor);
                return new CategorySpending(
                    g.Key,
                    NameOf(g.Key, names),
                    Money.FromMinor(amount),
                    total == 0 ? 0 : Math.Round(amount * 100m / total, 1, MidpointRounding.AwayFromZero),
                    g.Sum(b => b.Count));
            })
            .OrderByDescending(c => c.Amount)
            .ThenBy(c => c.CategoryName)
            .ToList();

        return TypedResults.Ok(new CategoryReport(cur, start, end, Money.FromMinor(total), categories));
    }

    private static async Task<Results<Ok<CategoryMonthReport>, ValidationProblem>> CategoryMonthsAsync(
        LedgerDbContext db, SpendingService spending, TimeProvider clock, string? from, string? to, string? currency, CancellationToken ct)
    {
        if (!TryResolveMonths(from, to, clock, out var start, out var end, out var problem))
        {
            return problem!;
        }
        return TypedResults.Ok(await BuildCategoryMonthsAsync(db, spending, start, end, ResolveCurrency(currency, spending), ct));
    }

    private static async Task<Results<FileContentHttpResult, ValidationProblem>> CategoryMonthsCsvAsync(
        LedgerDbContext db, SpendingService spending, TimeProvider clock, string? from, string? to, string? currency, CancellationToken ct)
    {
        if (!TryResolveMonths(from, to, clock, out var start, out var end, out var problem))
        {
            return problem!;
        }
        var report = await BuildCategoryMonthsAsync(db, spending, start, end, ResolveCurrency(currency, spending), ct);

        var csv = new StringBuilder();
        csv.Append("category,").AppendJoin(',', report.Months).Append(",total\n");
        foreach (var row in report.Categories)
        {
            csv.Append(Csv.Escape(row.CategoryName));
            foreach (var cell in row.Months)
            {
                csv.Append(',').Append(cell.Amount.ToString("0.00", CultureInfo.InvariantCulture));
            }
            csv.Append(',').Append(row.Total.ToString("0.00", CultureInfo.InvariantCulture)).Append('\n');
        }

        return TypedResults.File(
            Encoding.UTF8.GetBytes(csv.ToString()),
            "text/csv; charset=utf-8",
            $"spending-{report.From}-to-{report.To}-{report.Currency}.csv");
    }

    private static async Task<CategoryMonthReport> BuildCategoryMonthsAsync(
        LedgerDbContext db, SpendingService spending, YearMonth start, YearMonth end, string currency, CancellationToken ct)
    {
        var months = MonthsBetween(start, end);
        var buckets = (await spending.GetBucketsAsync(start.FirstDay, end.LastDay, currency, ct))
            .Where(b => b.Type == TransactionType.Expense)
            .ToList();
        var names = await CategoryNamesAsync(db, ct);

        var rows = buckets
            .GroupBy(b => b.CategoryId)
            .Select(g =>
            {
                var cells = months
                    .Select(m => new CategoryMonthCell(m.ToString(), Money.FromMinor(g.Where(b => b.Month == m).Sum(b => b.AmountMinor))))
                    .ToList();
                return new CategoryMonthRow(g.Key, NameOf(g.Key, names), cells, cells.Sum(c => c.Amount));
            })
            .OrderByDescending(r => r.Total)
            .ThenBy(r => r.CategoryName)
            .ToList();

        return new CategoryMonthReport(currency, start.ToString(), end.ToString(), months.Select(m => m.ToString()).ToList(), rows);
    }

    private static Task<Dictionary<int, string>> CategoryNamesAsync(LedgerDbContext db, CancellationToken ct) =>
        db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, ct);

    private static string NameOf(int? categoryId, Dictionary<int, string> names) =>
        categoryId is { } id && names.TryGetValue(id, out var name) ? name : Uncategorised;
}

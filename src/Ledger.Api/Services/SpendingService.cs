using Ledger.Api.Data;
using Ledger.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Ledger.Api.Services;

public sealed class LedgerOptions
{
    public const string SectionName = "Ledger";

    /// <summary>Currency used by budgets and as the default for reports.</summary>
    public string DefaultCurrency { get; set; } = "EUR";

    /// <summary>Share of a budget (0-1) at which it is reported as a warning.</summary>
    public decimal WarningThreshold { get; set; } = 0.8m;
}

/// <summary>A sum of transactions grouped by category and calendar month.</summary>
public sealed record SpendingBucket(int? CategoryId, YearMonth Month, TransactionType Type, long AmountMinor, int Count);

/// <summary>Aggregations shared by budgets and reports. Sums run in SQL on integer minor units.</summary>
public sealed class SpendingService(LedgerDbContext db, IOptions<LedgerOptions> options)
{
    public string DefaultCurrency => options.Value.DefaultCurrency;
    public decimal WarningThreshold => options.Value.WarningThreshold;

    public async Task<List<SpendingBucket>> GetBucketsAsync(
        DateOnly from, DateOnly to, string currency, CancellationToken ct)
    {
        var rows = await db.Transactions
            .AsNoTracking()
            .Where(t => t.Date >= from && t.Date <= to && t.Account!.Currency == currency && t.TransferId == null)
            .GroupBy(t => new { t.CategoryId, t.Date.Year, t.Date.Month, t.Type })
            .Select(g => new
            {
                g.Key.CategoryId,
                g.Key.Year,
                g.Key.Month,
                g.Key.Type,
                Amount = g.Sum(t => t.AmountMinor),
                Count = g.Count(),
            })
            .ToListAsync(ct);

        return rows
            .Select(r => new SpendingBucket(r.CategoryId, new YearMonth(r.Year, r.Month), r.Type, r.Amount, r.Count))
            .ToList();
    }

    /// <summary>Expense totals per category for one month in the default currency.</summary>
    public async Task<Dictionary<int, long>> GetMonthlyExpensesByCategoryAsync(YearMonth month, CancellationToken ct)
    {
        var buckets = await GetBucketsAsync(month.FirstDay, month.LastDay, DefaultCurrency, ct);
        return buckets
            .Where(b => b.Type == TransactionType.Expense && b.CategoryId is not null)
            .GroupBy(b => b.CategoryId!.Value)
            .ToDictionary(g => g.Key, g => g.Sum(b => b.AmountMinor));
    }
}

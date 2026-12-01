using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Ledger.Api.Domain;

namespace Ledger.Api.Contracts;

// ---------- accounts ----------

public sealed record AccountRequest(
    [property: Required, StringLength(100, MinimumLength = 1)] string Name,
    AccountType Type,
    [property: Required, RegularExpression("^[A-Z]{3}$", ErrorMessage = "Currency must be a 3-letter ISO 4217 code, e.g. EUR.")]
    string Currency,
    [property: Range(-1_000_000_000, 1_000_000_000)] decimal OpeningBalance = 0);

public sealed record AccountResponse(
    int Id,
    string Name,
    AccountType Type,
    string Currency,
    decimal OpeningBalance,
    [property: Description("Opening balance plus income minus expenses.")] decimal Balance,
    int TransactionCount,
    DateTimeOffset CreatedAt);

// ---------- categories ----------

public sealed record CategoryRequest(
    [property: Required, StringLength(60, MinimumLength = 1)] string Name,
    TransactionType Kind,
    [property: RegularExpression("^#[0-9a-fA-F]{6}$", ErrorMessage = "Color must be a hex value like #22c55e.")]
    string? Color = null);

public sealed record CategoryResponse(int Id, string Name, TransactionType Kind, string? Color);

// ---------- transactions ----------

public sealed record TransactionRequest(
    [property: Range(1, int.MaxValue)] int AccountId,
    int? CategoryId,
    TransactionType Type,
    [property: Range(typeof(decimal), "0.01", "1000000000", ErrorMessage = "Amount must be between 0.01 and 1,000,000,000.")]
    decimal Amount,
    DateOnly Date,
    [property: Required, StringLength(200, MinimumLength = 1)] string Description,
    [property: StringLength(2000)] string? Notes = null);

public sealed record TransactionResponse(
    int Id,
    int AccountId,
    string AccountName,
    int? CategoryId,
    string? CategoryName,
    TransactionType Type,
    decimal Amount,
    [property: Description("Negative for expenses, positive for income.")] decimal SignedAmount,
    string Currency,
    DateOnly Date,
    string Description,
    string? Notes,
    [property: Description("Set when this transaction is one leg of a transfer.")] Guid? TransferId);

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount, int TotalPages);

// ---------- transfers ----------

public sealed record TransferRequest(
    [property: Range(1, int.MaxValue)] int FromAccountId,
    [property: Range(1, int.MaxValue)] int ToAccountId,
    [property: Range(typeof(decimal), "0.01", "1000000000", ErrorMessage = "Amount must be between 0.01 and 1,000,000,000.")]
    decimal Amount,
    DateOnly Date,
    [property: Required, StringLength(200, MinimumLength = 1)] string Description);

public sealed record TransferResponse(
    Guid Id,
    int FromAccountId,
    string FromAccountName,
    int ToAccountId,
    string ToAccountName,
    decimal Amount,
    string Currency,
    DateOnly Date,
    string Description,
    int OutgoingTransactionId,
    int IncomingTransactionId);

// ---------- budgets ----------

public sealed record BudgetRequest(
    [property: Range(1, int.MaxValue)] int CategoryId,
    [property: Required, RegularExpression(@"^\d{4}-(0[1-9]|1[0-2])$", ErrorMessage = "Month must be formatted as yyyy-MM.")]
    string Month,
    [property: Range(typeof(decimal), "0.01", "1000000000")] decimal Limit);

public enum BudgetState
{
    Ok,
    Warning,
    Over,
}

public sealed record BudgetResponse(
    int Id,
    int CategoryId,
    string CategoryName,
    string Month,
    decimal Limit,
    decimal Spent,
    decimal Remaining,
    [property: Description("Spent as a percentage of the limit, rounded to one decimal.")] decimal PercentUsed,
    [property: Description("Ok below 80%, Warning from 80%, Over above 100%.")] BudgetState Status);

public sealed record CopyBudgetsResponse(
    string From,
    string To,
    [property: Description("Budgets created in the target month.")] IReadOnlyList<BudgetResponse> Created,
    [property: Description("Categories that already had a budget in the target month.")] int Skipped);

public sealed record BudgetAlert(
    int BudgetId,
    string CategoryName,
    string Month,
    decimal Limit,
    decimal Spent,
    decimal PercentUsed,
    BudgetState Status,
    string Message);

// ---------- reports ----------

public sealed record MonthlySummary(string Month, decimal Income, decimal Expenses, decimal Net);

public sealed record MonthlyReport(string Currency, string From, string To, IReadOnlyList<MonthlySummary> Months, decimal TotalIncome, decimal TotalExpenses, decimal Net);

public sealed record CategorySpending(int? CategoryId, string CategoryName, decimal Amount, decimal Share, int TransactionCount);

public sealed record CategoryReport(string Currency, DateOnly From, DateOnly To, decimal Total, IReadOnlyList<CategorySpending> Categories);

public sealed record CategoryMonthCell(string Month, decimal Amount);

public sealed record CategoryMonthRow(int? CategoryId, string CategoryName, IReadOnlyList<CategoryMonthCell> Months, decimal Total);

public sealed record CategoryMonthReport(string Currency, string From, string To, IReadOnlyList<string> Months, IReadOnlyList<CategoryMonthRow> Categories);

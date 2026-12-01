namespace Ledger.Api.Domain;

public enum AccountType
{
    Checking,
    Savings,
    CreditCard,
    Cash,
    Investment,
}

public enum TransactionType
{
    Expense,
    Income,
}

/// <summary>A place money is kept. Amounts are stored in minor units (cents) to avoid rounding errors.</summary>
public sealed class Account
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public AccountType Type { get; set; }

    /// <summary>ISO 4217 code, e.g. "EUR".</summary>
    public required string Currency { get; set; }

    public long OpeningBalanceMinor { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    public List<Transaction> Transactions { get; } = [];
}

/// <summary>A spending or income category, e.g. "Groceries" or "Salary".</summary>
public sealed class Category
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public TransactionType Kind { get; set; }

    /// <summary>Optional hex color for UIs, e.g. "#22c55e".</summary>
    public string? Color { get; set; }
}

public sealed class Transaction
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public Account? Account { get; set; }
    public int? CategoryId { get; set; }
    public Category? Category { get; set; }
    public TransactionType Type { get; set; }

    /// <summary>Always positive; <see cref="Type"/> gives the direction.</summary>
    public long AmountMinor { get; set; }

    public DateOnly Date { get; set; }
    public required string Description { get; set; }
    public string? Notes { get; set; }

    /// <summary>
    /// Set on both legs of a transfer between accounts. Transfers move money but are
    /// neither spending nor income, so budgets and reports ignore them.
    /// </summary>
    public Guid? TransferId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>A monthly spending limit for one expense category.</summary>
public sealed class Budget
{
    public int Id { get; set; }
    public int CategoryId { get; set; }
    public Category? Category { get; set; }

    /// <summary>First day of the budgeted month.</summary>
    public DateOnly Month { get; set; }

    public long LimitMinor { get; set; }
}

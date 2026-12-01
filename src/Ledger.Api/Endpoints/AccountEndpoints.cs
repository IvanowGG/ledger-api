using Ledger.Api.Contracts;
using Ledger.Api.Data;
using Ledger.Api.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Api.Endpoints;

public static class AccountEndpoints
{
    public static RouteGroupBuilder MapAccountEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/accounts").WithTags("Accounts");

        group.MapGet("/", ListAsync).WithSummary("List accounts with current balances");
        group.MapGet("/{id:int}", GetAsync).WithName("GetAccount").WithSummary("Get an account");
        group.MapPost("/", CreateAsync).WithSummary("Create an account");
        group.MapPut("/{id:int}", UpdateAsync).WithSummary("Update an account");
        group.MapDelete("/{id:int}", DeleteAsync)
            .WithSummary("Delete an account")
            .WithDescription("Accounts that still have transactions cannot be deleted (409).");

        return group;
    }

    private static IQueryable<AccountResponse> Project(IQueryable<Account> accounts) =>
        accounts.Select(a => new
        {
            Account = a,
            Income = a.Transactions.Where(t => t.Type == TransactionType.Income).Sum(t => (long?)t.AmountMinor) ?? 0,
            Expenses = a.Transactions.Where(t => t.Type == TransactionType.Expense).Sum(t => (long?)t.AmountMinor) ?? 0,
            Count = a.Transactions.Count,
        })
        .Select(x => new AccountResponse(
            x.Account.Id,
            x.Account.Name,
            x.Account.Type,
            x.Account.Currency,
            // Money.FromMinor runs client-side (top-level projection), so SQLite never does decimal math.
            Money.FromMinor(x.Account.OpeningBalanceMinor),
            Money.FromMinor(x.Account.OpeningBalanceMinor + x.Income - x.Expenses),
            x.Count,
            x.Account.CreatedAt));

    private static async Task<Ok<List<AccountResponse>>> ListAsync(LedgerDbContext db, CancellationToken ct) =>
        TypedResults.Ok(await Project(db.Accounts.OrderBy(a => a.Name)).ToListAsync(ct));

    private static async Task<Results<Ok<AccountResponse>, ProblemHttpResult>> GetAsync(
        int id, LedgerDbContext db, CancellationToken ct)
    {
        var account = await Project(db.Accounts.Where(a => a.Id == id)).SingleOrDefaultAsync(ct);
        return account is null ? Problems.NotFound("Account", id) : TypedResults.Ok(account);
    }

    private static async Task<Results<CreatedAtRoute<AccountResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        AccountRequest request, LedgerDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (Validate(request) is { } invalid)
        {
            return invalid;
        }
        if (await db.Accounts.AnyAsync(a => a.Name == request.Name.Trim(), ct))
        {
            return Problems.Conflict($"An account named '{request.Name.Trim()}' already exists.");
        }

        var account = new Account
        {
            Name = request.Name.Trim(),
            Type = request.Type,
            Currency = request.Currency,
            OpeningBalanceMinor = Money.ToMinor(request.OpeningBalance),
            CreatedAt = clock.GetUtcNow(),
        };
        db.Accounts.Add(account);
        await db.SaveChangesAsync(ct);

        var response = await Project(db.Accounts.Where(a => a.Id == account.Id)).SingleAsync(ct);
        return TypedResults.CreatedAtRoute(response, "GetAccount", new { id = account.Id });
    }

    private static async Task<Results<Ok<AccountResponse>, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        int id, AccountRequest request, LedgerDbContext db, CancellationToken ct)
    {
        if (Validate(request) is { } invalid)
        {
            return invalid;
        }
        var account = await db.Accounts.FindAsync([id], ct);
        if (account is null)
        {
            return Problems.NotFound("Account", id);
        }
        if (await db.Accounts.AnyAsync(a => a.Id != id && a.Name == request.Name.Trim(), ct))
        {
            return Problems.Conflict($"An account named '{request.Name.Trim()}' already exists.");
        }
        if (account.Currency != request.Currency && await db.Transactions.AnyAsync(t => t.AccountId == id, ct))
        {
            return Problems.Conflict("The currency of an account with transactions cannot be changed.");
        }

        account.Name = request.Name.Trim();
        account.Type = request.Type;
        account.Currency = request.Currency;
        account.OpeningBalanceMinor = Money.ToMinor(request.OpeningBalance);
        await db.SaveChangesAsync(ct);

        return TypedResults.Ok(await Project(db.Accounts.Where(a => a.Id == id)).SingleAsync(ct));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        int id, LedgerDbContext db, CancellationToken ct)
    {
        var account = await db.Accounts.FindAsync([id], ct);
        if (account is null)
        {
            return Problems.NotFound("Account", id);
        }
        if (await db.Transactions.AnyAsync(t => t.AccountId == id, ct))
        {
            return Problems.Conflict("The account still has transactions. Delete or move them first.");
        }
        db.Accounts.Remove(account);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    private static ValidationProblem? Validate(AccountRequest request) =>
        Money.HasValidScale(request.OpeningBalance)
            ? null
            : Problems.Validation(nameof(AccountRequest.OpeningBalance), "Opening balance can have at most two decimal places.");
}

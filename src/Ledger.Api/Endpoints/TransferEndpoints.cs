using Ledger.Api.Contracts;
using Ledger.Api.Data;
using Ledger.Api.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Api.Endpoints;

/// <summary>
/// Transfers move money between two accounts in the same currency. Each transfer is stored as an
/// outgoing (expense) and an incoming (income) transaction that share a TransferId, so balances stay
/// correct while budgets and reports ignore the movement.
/// </summary>
public static class TransferEndpoints
{
    public static RouteGroupBuilder MapTransferEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/transfers").WithTags("Transfers");

        group.MapGet("/", ListAsync).WithSummary("List transfers (newest first)");
        group.MapGet("/{id:guid}", GetAsync).WithName("GetTransfer").WithSummary("Get a transfer");
        group.MapPost("/", CreateAsync)
            .WithSummary("Move money between two accounts")
            .WithDescription("Both accounts must use the same currency. Transfers do not count as spending or income in budgets and reports.");
        group.MapDelete("/{id:guid}", DeleteAsync).WithSummary("Delete a transfer (both legs)");

        return group;
    }

    private static async Task<List<TransferResponse>> QueryAsync(LedgerDbContext db, Guid? id, CancellationToken ct)
    {
        var legs = await db.Transactions
            .AsNoTracking()
            .Where(t => t.TransferId != null && (id == null || t.TransferId == id))
            .Select(t => new
            {
                TransferId = t.TransferId!.Value,
                t.Id,
                t.Type,
                t.AccountId,
                AccountName = t.Account!.Name,
                t.Account.Currency,
                t.AmountMinor,
                t.Date,
                t.Description,
            })
            .ToListAsync(ct);

        return legs
            .GroupBy(l => l.TransferId)
            .Select(g =>
            {
                var outgoing = g.Single(l => l.Type == TransactionType.Expense);
                var incoming = g.Single(l => l.Type == TransactionType.Income);
                return new TransferResponse(
                    g.Key,
                    outgoing.AccountId,
                    outgoing.AccountName,
                    incoming.AccountId,
                    incoming.AccountName,
                    Money.FromMinor(outgoing.AmountMinor),
                    outgoing.Currency,
                    outgoing.Date,
                    outgoing.Description,
                    outgoing.Id,
                    incoming.Id);
            })
            .OrderByDescending(t => t.Date)
            .ThenByDescending(t => t.OutgoingTransactionId)
            .ToList();
    }

    private static async Task<Ok<List<TransferResponse>>> ListAsync(LedgerDbContext db, CancellationToken ct) =>
        TypedResults.Ok(await QueryAsync(db, null, ct));

    private static async Task<Results<Ok<TransferResponse>, ProblemHttpResult>> GetAsync(
        Guid id, LedgerDbContext db, CancellationToken ct)
    {
        var transfer = (await QueryAsync(db, id, ct)).SingleOrDefault();
        return transfer is null ? TransferNotFound(id) : TypedResults.Ok(transfer);
    }

    private static async Task<Results<CreatedAtRoute<TransferResponse>, ValidationProblem>> CreateAsync(
        TransferRequest request, LedgerDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Money.HasValidScale(request.Amount))
        {
            errors[nameof(request.Amount)] = ["Amount can have at most two decimal places."];
        }
        if (request.Date == default)
        {
            errors[nameof(request.Date)] = ["Date is required (yyyy-MM-dd)."];
        }
        if (request.FromAccountId == request.ToAccountId)
        {
            errors[nameof(request.ToAccountId)] = ["Choose two different accounts."];
        }

        var accounts = await db.Accounts
            .Where(a => a.Id == request.FromAccountId || a.Id == request.ToAccountId)
            .ToDictionaryAsync(a => a.Id, ct);
        if (!accounts.TryGetValue(request.FromAccountId, out var from))
        {
            errors[nameof(request.FromAccountId)] = [$"Account {request.FromAccountId} does not exist."];
        }
        if (!accounts.TryGetValue(request.ToAccountId, out var to))
        {
            errors[nameof(request.ToAccountId)] = [$"Account {request.ToAccountId} does not exist."];
        }
        if (from is not null && to is not null && from.Currency != to.Currency)
        {
            errors[nameof(request.ToAccountId)] = [$"Both accounts must use the same currency ({from.Currency} vs {to.Currency})."];
        }
        if (errors.Count > 0)
        {
            return Problems.Validation(errors);
        }

        var transferId = Guid.CreateVersion7(clock.GetUtcNow());
        var description = request.Description.Trim();
        var amount = Money.ToMinor(request.Amount);
        var now = clock.GetUtcNow();
        db.Transactions.AddRange(
            new Transaction
            {
                AccountId = request.FromAccountId,
                Type = TransactionType.Expense,
                AmountMinor = amount,
                Date = request.Date,
                Description = description,
                TransferId = transferId,
                CreatedAt = now,
            },
            new Transaction
            {
                AccountId = request.ToAccountId,
                Type = TransactionType.Income,
                AmountMinor = amount,
                Date = request.Date,
                Description = description,
                TransferId = transferId,
                CreatedAt = now,
            });
        await db.SaveChangesAsync(ct);

        var response = (await QueryAsync(db, transferId, ct)).Single();
        return TypedResults.CreatedAtRoute(response, "GetTransfer", new { id = transferId });
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        Guid id, LedgerDbContext db, CancellationToken ct)
    {
        var deleted = await db.Transactions.Where(t => t.TransferId == id).ExecuteDeleteAsync(ct);
        return deleted == 0 ? TransferNotFound(id) : TypedResults.NoContent();
    }

    private static ProblemHttpResult TransferNotFound(Guid id) =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Transfer not found",
            detail: $"Transfer {id} does not exist.");
}

using System.Globalization;
using System.Text;
using Ledger.Api.Contracts;
using Ledger.Api.Data;
using Ledger.Api.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Api.Endpoints;

/// <summary>Query-string filters shared by the list and CSV export endpoints.</summary>
public sealed record TransactionFilter(
    DateOnly? From,
    DateOnly? To,
    int? AccountId,
    int? CategoryId,
    TransactionType? Type,
    string? Search,
    int? Page,
    int? PageSize);

public static class TransactionEndpoints
{
    public const int MaxPageSize = 200;

    public static RouteGroupBuilder MapTransactionEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/transactions").WithTags("Transactions");

        group.MapGet("/", ListAsync)
            .WithSummary("List transactions (newest first) with filters and paging");
        group.MapGet("/export.csv", ExportCsvAsync)
            .WithSummary("Export transactions as CSV")
            .WithDescription("Accepts the same filters as the list endpoint and returns every matching row.")
            .Produces<string>(StatusCodes.Status200OK, "text/csv");
        group.MapGet("/{id:int}", GetAsync).WithName("GetTransaction").WithSummary("Get a transaction");
        group.MapPost("/", CreateAsync).WithSummary("Record a transaction");
        group.MapPut("/{id:int}", UpdateAsync).WithSummary("Update a transaction");
        group.MapDelete("/{id:int}", DeleteAsync).WithSummary("Delete a transaction");

        return group;
    }

    private static IQueryable<Transaction> ApplyFilter(IQueryable<Transaction> query, TransactionFilter filter)
    {
        if (filter.From is { } from)
        {
            query = query.Where(t => t.Date >= from);
        }
        if (filter.To is { } to)
        {
            query = query.Where(t => t.Date <= to);
        }
        if (filter.AccountId is { } accountId)
        {
            query = query.Where(t => t.AccountId == accountId);
        }
        if (filter.CategoryId is { } categoryId)
        {
            query = query.Where(t => t.CategoryId == categoryId);
        }
        if (filter.Type is { } type)
        {
            query = query.Where(t => t.Type == type);
        }
        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var pattern = $"%{filter.Search.Trim()}%";
            query = query.Where(t => EF.Functions.Like(t.Description, pattern) ||
                                     (t.Notes != null && EF.Functions.Like(t.Notes, pattern)));
        }
        return query;
    }

    private static IQueryable<TransactionResponse> Project(IQueryable<Transaction> query) =>
        query.Select(t => new TransactionResponse(
            t.Id,
            t.AccountId,
            t.Account!.Name,
            t.CategoryId,
            t.Category != null ? t.Category.Name : null,
            t.Type,
            t.AmountMinor / (decimal)Money.Scale,
            (t.Type == TransactionType.Expense ? -t.AmountMinor : t.AmountMinor) / (decimal)Money.Scale,
            t.Account.Currency,
            t.Date,
            t.Description,
            t.Notes,
            t.TransferId));

    private static async Task<Results<Ok<PagedResponse<TransactionResponse>>, ValidationProblem>> ListAsync(
        LedgerDbContext db, [AsParameters] TransactionFilter filter, CancellationToken ct)
    {
        var page = filter.Page ?? 1;
        var pageSize = filter.PageSize ?? 50;
        if (page < 1 || pageSize < 1 || pageSize > MaxPageSize)
        {
            return Problems.Validation(new Dictionary<string, string[]>
            {
                ["Paging"] = [$"page must be >= 1 and pageSize between 1 and {MaxPageSize}."],
            });
        }
        if (filter.From > filter.To)
        {
            return Problems.Validation("From", "from must be on or before to.");
        }

        var query = ApplyFilter(db.Transactions.AsNoTracking(), filter);
        var total = await query.CountAsync(ct);
        var items = await Project(query.OrderByDescending(t => t.Date).ThenByDescending(t => t.Id))
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var totalPages = (int)Math.Ceiling(total / (double)pageSize);
        return TypedResults.Ok(new PagedResponse<TransactionResponse>(items, page, pageSize, total, totalPages));
    }

    private static async Task<Results<FileContentHttpResult, ValidationProblem>> ExportCsvAsync(
        LedgerDbContext db, [AsParameters] TransactionFilter filter, CancellationToken ct)
    {
        var (from, to) = (filter.From, filter.To);
        if (from > to)
        {
            return Problems.Validation("From", "from must be on or before to.");
        }
        var rows = await Project(ApplyFilter(db.Transactions.AsNoTracking(), filter)
                .OrderBy(t => t.Date).ThenBy(t => t.Id))
            .ToListAsync(ct);

        var csv = new StringBuilder();
        // Always "\n" line endings, independent of the server OS.
        csv.Append("id,date,account,category,type,amount,currency,description,notes\n");
        foreach (var t in rows)
        {
            csv.AppendJoin(',',
                t.Id.ToString(CultureInfo.InvariantCulture),
                t.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Csv.Escape(t.AccountName),
                Csv.Escape(t.CategoryName),
                t.Type.ToString(),
                t.SignedAmount.ToString("0.00", CultureInfo.InvariantCulture),
                t.Currency,
                Csv.Escape(t.Description),
                Csv.Escape(t.Notes));
            csv.Append('\n');
        }

        var fileName = $"transactions-{from?.ToString("yyyyMMdd", CultureInfo.InvariantCulture) ?? "all"}" +
                       $"-{to?.ToString("yyyyMMdd", CultureInfo.InvariantCulture) ?? "all"}.csv";
        return TypedResults.File(Encoding.UTF8.GetBytes(csv.ToString()), "text/csv; charset=utf-8", fileName);
    }

    private static async Task<Results<Ok<TransactionResponse>, ProblemHttpResult>> GetAsync(
        int id, LedgerDbContext db, CancellationToken ct)
    {
        var transaction = await Project(db.Transactions.Where(t => t.Id == id)).SingleOrDefaultAsync(ct);
        return transaction is null ? Problems.NotFound("Transaction", id) : TypedResults.Ok(transaction);
    }

    private static async Task<Results<CreatedAtRoute<TransactionResponse>, ValidationProblem>> CreateAsync(
        TransactionRequest request, LedgerDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (await ValidateAsync(request, db, ct) is { } invalid)
        {
            return invalid;
        }
        var transaction = new Transaction
        {
            AccountId = request.AccountId,
            CategoryId = request.CategoryId,
            Type = request.Type,
            AmountMinor = Money.ToMinor(request.Amount),
            Date = request.Date,
            Description = request.Description.Trim(),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            CreatedAt = clock.GetUtcNow(),
        };
        db.Transactions.Add(transaction);
        await db.SaveChangesAsync(ct);

        var response = await Project(db.Transactions.Where(t => t.Id == transaction.Id)).SingleAsync(ct);
        return TypedResults.CreatedAtRoute(response, "GetTransaction", new { id = transaction.Id });
    }

    private static async Task<Results<Ok<TransactionResponse>, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        int id, TransactionRequest request, LedgerDbContext db, CancellationToken ct)
    {
        var transaction = await db.Transactions.FindAsync([id], ct);
        if (transaction is null)
        {
            return Problems.NotFound("Transaction", id);
        }
        if (transaction.TransferId is { } transferId)
        {
            return TransferLegConflict(transferId);
        }
        if (await ValidateAsync(request, db, ct) is { } invalid)
        {
            return invalid;
        }

        transaction.AccountId = request.AccountId;
        transaction.CategoryId = request.CategoryId;
        transaction.Type = request.Type;
        transaction.AmountMinor = Money.ToMinor(request.Amount);
        transaction.Date = request.Date;
        transaction.Description = request.Description.Trim();
        transaction.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        await db.SaveChangesAsync(ct);

        return TypedResults.Ok(await Project(db.Transactions.Where(t => t.Id == id)).SingleAsync(ct));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        int id, LedgerDbContext db, CancellationToken ct)
    {
        var transferId = await db.Transactions.Where(t => t.Id == id).Select(t => new { t.TransferId }).SingleOrDefaultAsync(ct);
        if (transferId is null)
        {
            return Problems.NotFound("Transaction", id);
        }
        if (transferId.TransferId is { } transfer)
        {
            return TransferLegConflict(transfer);
        }
        await db.Transactions.Where(t => t.Id == id).ExecuteDeleteAsync(ct);
        return TypedResults.NoContent();
    }

    private static ProblemHttpResult TransferLegConflict(Guid transferId) =>
        Problems.Conflict($"This transaction is part of transfer {transferId}. Use /api/transfers/{transferId} instead.");

    /// <summary>Business rules that need the database: references exist and kinds match.</summary>
    private static async Task<ValidationProblem?> ValidateAsync(TransactionRequest request, LedgerDbContext db, CancellationToken ct)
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
        if (!await db.Accounts.AnyAsync(a => a.Id == request.AccountId, ct))
        {
            errors[nameof(request.AccountId)] = [$"Account {request.AccountId} does not exist."];
        }
        if (request.CategoryId is { } categoryId)
        {
            var kind = await db.Categories.Where(c => c.Id == categoryId).Select(c => (TransactionType?)c.Kind).SingleOrDefaultAsync(ct);
            if (kind is null)
            {
                errors[nameof(request.CategoryId)] = [$"Category {categoryId} does not exist."];
            }
            else if (kind != request.Type)
            {
                errors[nameof(request.CategoryId)] = [$"Category {categoryId} is an {kind.ToString()!.ToLowerInvariant()} category and cannot be used for an {request.Type.ToString().ToLowerInvariant()}."];
            }
        }
        return errors.Count == 0 ? null : Problems.Validation(errors);
    }
}

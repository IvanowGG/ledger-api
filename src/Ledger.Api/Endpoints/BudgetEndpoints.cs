using Ledger.Api.Contracts;
using Ledger.Api.Data;
using Ledger.Api.Domain;
using Ledger.Api.Services;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Api.Endpoints;

public static class BudgetEndpoints
{
    public static RouteGroupBuilder MapBudgetEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/budgets").WithTags("Budgets");

        group.MapGet("/", ListAsync)
            .WithSummary("List budgets with spending progress")
            .WithDescription("Pass month=yyyy-MM to limit the list to one month.");
        group.MapGet("/alerts", AlertsAsync)
            .WithSummary("Budgets at or over the warning threshold")
            .WithDescription("Defaults to the current month. Spending is counted in the default currency.");
        group.MapPost("/copy", CopyAsync)
            .WithSummary("Copy one month's budgets to another month")
            .WithDescription("Query: from=yyyy-MM, to=yyyy-MM. Categories that already have a budget in the target month are skipped.");
        group.MapGet("/{id:int}", GetAsync).WithName("GetBudget").WithSummary("Get a budget with progress");
        group.MapPost("/", CreateAsync).WithSummary("Create a monthly budget for an expense category");
        group.MapPut("/{id:int}", UpdateAsync).WithSummary("Update a budget");
        group.MapDelete("/{id:int}", DeleteAsync).WithSummary("Delete a budget");

        return group;
    }

    internal static BudgetState StateFor(long spent, long limit, decimal warningThreshold) =>
        spent > limit ? BudgetState.Over
        : spent >= limit * warningThreshold ? BudgetState.Warning
        : BudgetState.Ok;

    private static async Task<List<BudgetResponse>> BuildAsync(
        IQueryable<Budget> budgets, SpendingService spending, CancellationToken ct)
    {
        var rows = await budgets.AsNoTracking()
            .Select(b => new { b.Id, b.CategoryId, CategoryName = b.Category!.Name, b.Month, b.LimitMinor })
            .ToListAsync(ct);

        var spentByMonth = new Dictionary<YearMonth, Dictionary<int, long>>();
        foreach (var month in rows.Select(r => YearMonth.FromDate(r.Month)).Distinct())
        {
            spentByMonth[month] = await spending.GetMonthlyExpensesByCategoryAsync(month, ct);
        }

        return rows
            .Select(r =>
            {
                var month = YearMonth.FromDate(r.Month);
                var spent = spentByMonth[month].GetValueOrDefault(r.CategoryId);
                var percent = Math.Round(spent * 100m / r.LimitMinor, 1, MidpointRounding.AwayFromZero);
                return new BudgetResponse(
                    r.Id,
                    r.CategoryId,
                    r.CategoryName,
                    month.ToString(),
                    Money.FromMinor(r.LimitMinor),
                    Money.FromMinor(spent),
                    Money.FromMinor(r.LimitMinor - spent),
                    percent,
                    StateFor(spent, r.LimitMinor, spending.WarningThreshold));
            })
            .OrderByDescending(b => b.Month)
            .ThenBy(b => b.CategoryName)
            .ToList();
    }

    private static async Task<Results<Ok<List<BudgetResponse>>, ValidationProblem>> ListAsync(
        LedgerDbContext db, SpendingService spending, string? month, CancellationToken ct)
    {
        var query = db.Budgets.AsQueryable();
        if (month is not null)
        {
            if (!YearMonth.TryParse(month, out var ym))
            {
                return Problems.Validation("Month", "month must be formatted as yyyy-MM.");
            }
            query = query.Where(b => b.Month == ym.FirstDay);
        }
        return TypedResults.Ok(await BuildAsync(query, spending, ct));
    }

    private static async Task<Results<Ok<List<BudgetAlert>>, ValidationProblem>> AlertsAsync(
        LedgerDbContext db, SpendingService spending, TimeProvider clock, string? month, CancellationToken ct)
    {
        YearMonth ym;
        if (month is null)
        {
            ym = YearMonth.FromDate(DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
        }
        else if (!YearMonth.TryParse(month, out ym))
        {
            return Problems.Validation("Month", "month must be formatted as yyyy-MM.");
        }

        var budgets = await BuildAsync(db.Budgets.Where(b => b.Month == ym.FirstDay), spending, ct);
        var alerts = budgets
            .Where(b => b.Status != BudgetState.Ok)
            .OrderByDescending(b => b.PercentUsed)
            .Select(b => new BudgetAlert(
                b.Id,
                b.CategoryName,
                b.Month,
                b.Limit,
                b.Spent,
                b.PercentUsed,
                b.Status,
                b.Status == BudgetState.Over
                    ? $"{b.CategoryName} is over budget by {-b.Remaining:0.00} {spending.DefaultCurrency} ({b.PercentUsed:0.#}% used)."
                    : $"{b.CategoryName} has used {b.PercentUsed:0.#}% of its budget; {b.Remaining:0.00} {spending.DefaultCurrency} left."))
            .ToList();
        return TypedResults.Ok(alerts);
    }

    private static async Task<Results<Ok<CopyBudgetsResponse>, ValidationProblem>> CopyAsync(
        LedgerDbContext db, SpendingService spending, string? from, string? to, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (!YearMonth.TryParse(from, out var source))
        {
            errors["From"] = ["from must be formatted as yyyy-MM."];
        }
        if (!YearMonth.TryParse(to, out var target))
        {
            errors["To"] = ["to must be formatted as yyyy-MM."];
        }
        if (errors.Count == 0 && source == target)
        {
            errors["To"] = ["to must be a different month than from."];
        }
        if (errors.Count > 0)
        {
            return Problems.Validation(errors);
        }

        var existing = await db.Budgets.Where(b => b.Month == target.FirstDay).Select(b => b.CategoryId).ToListAsync(ct);
        var sourceBudgets = await db.Budgets.AsNoTracking().Where(b => b.Month == source.FirstDay).ToListAsync(ct);
        var copies = sourceBudgets
            .Where(b => !existing.Contains(b.CategoryId))
            .Select(b => new Budget { CategoryId = b.CategoryId, Month = target.FirstDay, LimitMinor = b.LimitMinor })
            .ToList();

        db.Budgets.AddRange(copies);
        await db.SaveChangesAsync(ct);

        var ids = copies.Select(c => c.Id).ToList();
        var created = await BuildAsync(db.Budgets.Where(b => ids.Contains(b.Id)), spending, ct);
        return TypedResults.Ok(new CopyBudgetsResponse(source.ToString(), target.ToString(), created, sourceBudgets.Count - copies.Count));
    }

    private static async Task<Results<Ok<BudgetResponse>, ProblemHttpResult>> GetAsync(
        int id, LedgerDbContext db, SpendingService spending, CancellationToken ct)
    {
        var budget = (await BuildAsync(db.Budgets.Where(b => b.Id == id), spending, ct)).SingleOrDefault();
        return budget is null ? Problems.NotFound("Budget", id) : TypedResults.Ok(budget);
    }

    private static async Task<Results<CreatedAtRoute<BudgetResponse>, ValidationProblem, ProblemHttpResult>> CreateAsync(
        BudgetRequest request, LedgerDbContext db, SpendingService spending, CancellationToken ct)
    {
        if (await ValidateAsync(request, db, ct) is { } invalid)
        {
            return invalid;
        }
        var month = YearMonth.Parse(request.Month);
        if (await db.Budgets.AnyAsync(b => b.CategoryId == request.CategoryId && b.Month == month.FirstDay, ct))
        {
            return Problems.Conflict($"A budget for category {request.CategoryId} in {month} already exists.");
        }

        var budget = new Budget { CategoryId = request.CategoryId, Month = month.FirstDay, LimitMinor = Money.ToMinor(request.Limit) };
        db.Budgets.Add(budget);
        await db.SaveChangesAsync(ct);

        var response = (await BuildAsync(db.Budgets.Where(b => b.Id == budget.Id), spending, ct)).Single();
        return TypedResults.CreatedAtRoute(response, "GetBudget", new { id = budget.Id });
    }

    private static async Task<Results<Ok<BudgetResponse>, ValidationProblem, ProblemHttpResult>> UpdateAsync(
        int id, BudgetRequest request, LedgerDbContext db, SpendingService spending, CancellationToken ct)
    {
        var budget = await db.Budgets.FindAsync([id], ct);
        if (budget is null)
        {
            return Problems.NotFound("Budget", id);
        }
        if (await ValidateAsync(request, db, ct) is { } invalid)
        {
            return invalid;
        }
        var month = YearMonth.Parse(request.Month);
        if (await db.Budgets.AnyAsync(b => b.Id != id && b.CategoryId == request.CategoryId && b.Month == month.FirstDay, ct))
        {
            return Problems.Conflict($"A budget for category {request.CategoryId} in {month} already exists.");
        }

        budget.CategoryId = request.CategoryId;
        budget.Month = month.FirstDay;
        budget.LimitMinor = Money.ToMinor(request.Limit);
        await db.SaveChangesAsync(ct);

        return TypedResults.Ok((await BuildAsync(db.Budgets.Where(b => b.Id == id), spending, ct)).Single());
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        int id, LedgerDbContext db, CancellationToken ct)
    {
        var deleted = await db.Budgets.Where(b => b.Id == id).ExecuteDeleteAsync(ct);
        return deleted == 0 ? Problems.NotFound("Budget", id) : TypedResults.NoContent();
    }

    private static async Task<ValidationProblem?> ValidateAsync(BudgetRequest request, LedgerDbContext db, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (!YearMonth.TryParse(request.Month, out _))
        {
            errors[nameof(request.Month)] = ["Month must be formatted as yyyy-MM."];
        }
        if (!Money.HasValidScale(request.Limit))
        {
            errors[nameof(request.Limit)] = ["Limit can have at most two decimal places."];
        }
        var kind = await db.Categories.Where(c => c.Id == request.CategoryId).Select(c => (TransactionType?)c.Kind).SingleOrDefaultAsync(ct);
        if (kind is null)
        {
            errors[nameof(request.CategoryId)] = [$"Category {request.CategoryId} does not exist."];
        }
        else if (kind != TransactionType.Expense)
        {
            errors[nameof(request.CategoryId)] = ["Budgets can only be set for expense categories."];
        }
        return errors.Count == 0 ? null : Problems.Validation(errors);
    }
}

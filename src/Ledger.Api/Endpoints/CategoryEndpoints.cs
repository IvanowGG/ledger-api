using Ledger.Api.Contracts;
using Ledger.Api.Data;
using Ledger.Api.Domain;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Api.Endpoints;

public static class CategoryEndpoints
{
    public static RouteGroupBuilder MapCategoryEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/categories").WithTags("Categories");

        group.MapGet("/", ListAsync).WithSummary("List categories, optionally filtered by kind");
        group.MapGet("/{id:int}", GetAsync).WithName("GetCategory").WithSummary("Get a category");
        group.MapPost("/", CreateAsync).WithSummary("Create a category");
        group.MapPut("/{id:int}", UpdateAsync).WithSummary("Update a category");
        group.MapDelete("/{id:int}", DeleteAsync)
            .WithSummary("Delete a category")
            .WithDescription("Transactions keep existing but become uncategorised; budgets for the category are removed.");

        return group;
    }

    internal static CategoryResponse ToResponse(Category c) => new(c.Id, c.Name, c.Kind, c.Color);

    private static async Task<Ok<List<CategoryResponse>>> ListAsync(
        LedgerDbContext db, TransactionType? kind, CancellationToken ct)
    {
        var query = db.Categories.AsNoTracking();
        if (kind is not null)
        {
            query = query.Where(c => c.Kind == kind);
        }
        var categories = await query.OrderBy(c => c.Kind).ThenBy(c => c.Name).ToListAsync(ct);
        return TypedResults.Ok(categories.Select(ToResponse).ToList());
    }

    private static async Task<Results<Ok<CategoryResponse>, ProblemHttpResult>> GetAsync(
        int id, LedgerDbContext db, CancellationToken ct)
    {
        var category = await db.Categories.FindAsync([id], ct);
        return category is null ? Problems.NotFound("Category", id) : TypedResults.Ok(ToResponse(category));
    }

    private static async Task<Results<CreatedAtRoute<CategoryResponse>, ProblemHttpResult>> CreateAsync(
        CategoryRequest request, LedgerDbContext db, CancellationToken ct)
    {
        var name = request.Name.Trim();
        if (await db.Categories.AnyAsync(c => c.Name == name && c.Kind == request.Kind, ct))
        {
            return Problems.Conflict($"A {request.Kind.ToString().ToLowerInvariant()} category named '{name}' already exists.");
        }
        var category = new Category { Name = name, Kind = request.Kind, Color = request.Color?.ToLowerInvariant() };
        db.Categories.Add(category);
        await db.SaveChangesAsync(ct);
        return TypedResults.CreatedAtRoute(ToResponse(category), "GetCategory", new { id = category.Id });
    }

    private static async Task<Results<Ok<CategoryResponse>, ProblemHttpResult>> UpdateAsync(
        int id, CategoryRequest request, LedgerDbContext db, CancellationToken ct)
    {
        var category = await db.Categories.FindAsync([id], ct);
        if (category is null)
        {
            return Problems.NotFound("Category", id);
        }
        var name = request.Name.Trim();
        if (await db.Categories.AnyAsync(c => c.Id != id && c.Name == name && c.Kind == request.Kind, ct))
        {
            return Problems.Conflict($"A {request.Kind.ToString().ToLowerInvariant()} category named '{name}' already exists.");
        }
        if (category.Kind != request.Kind && await db.Transactions.AnyAsync(t => t.CategoryId == id, ct))
        {
            return Problems.Conflict("The kind of a category that is used by transactions cannot be changed.");
        }

        category.Name = name;
        category.Kind = request.Kind;
        category.Color = request.Color?.ToLowerInvariant();
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(ToResponse(category));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        int id, LedgerDbContext db, CancellationToken ct)
    {
        var category = await db.Categories.FindAsync([id], ct);
        if (category is null)
        {
            return Problems.NotFound("Category", id);
        }
        db.Categories.Remove(category);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }
}

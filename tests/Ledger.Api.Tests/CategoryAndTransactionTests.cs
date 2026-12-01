using System.Net;
using Ledger.Api.Contracts;
using Ledger.Api.Domain;
using Ledger.Api.Tests.Infrastructure;

namespace Ledger.Api.Tests;

public sealed class CategoryAndTransactionTests : IAsyncLifetime
{
    private readonly TestApi _api = TestApi.Create();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    // ---------- categories ----------

    [Fact]
    public async Task Categories_can_be_created_filtered_and_renamed()
    {
        var groceries = await _api.CreateCategoryAsync("Groceries");
        await _api.CreateCategoryAsync("Salary", TransactionType.Income);

        var expenses = await _api.GetAsync<List<CategoryResponse>>("/api/categories?kind=Expense");
        Assert.Equal(["Groceries"], expenses.Select(c => c.Name));

        var renamed = await _api.ReadAsync<CategoryResponse>(
            await _api.PutAsync($"/api/categories/{groceries.Id}", new CategoryRequest("Food", TransactionType.Expense, "#22C55E")));
        Assert.Equal("Food", renamed.Name);
        Assert.Equal("#22c55e", renamed.Color);
    }

    [Fact]
    public async Task Same_name_is_allowed_for_different_kinds_but_not_twice()
    {
        await _api.CreateCategoryAsync("Gifts");
        await _api.CreateCategoryAsync("Gifts", TransactionType.Income);

        var duplicate = await _api.PostAsync("/api/categories", new CategoryRequest("Gifts", TransactionType.Expense));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task Invalid_color_is_rejected()
    {
        var response = await _api.PostAsync("/api/categories", new CategoryRequest("Fun", TransactionType.Expense, "red"));
        var problem = await _api.ReadAsync<ValidationProblemBody>(response, HttpStatusCode.BadRequest);
        Assert.Contains("Color", problem.Errors.Keys);
    }

    [Fact]
    public async Task Deleting_a_category_uncategorises_transactions_and_removes_budgets()
    {
        var account = await _api.CreateAccountAsync();
        var food = await _api.CreateCategoryAsync("Food");
        var transaction = await _api.CreateTransactionAsync(account.Id, food.Id, TransactionType.Expense, 12m, "2026-03-02");
        await _api.CreateBudgetAsync(food.Id, "2026-03", 100m);

        Assert.Equal(HttpStatusCode.NoContent, (await _api.DeleteAsync($"/api/categories/{food.Id}")).StatusCode);

        var reloaded = await _api.GetAsync<TransactionResponse>($"/api/transactions/{transaction.Id}");
        Assert.Null(reloaded.CategoryId);
        Assert.Empty(await _api.GetAsync<List<BudgetResponse>>("/api/budgets"));
    }

    [Fact]
    public async Task Category_kind_cannot_change_while_in_use()
    {
        var account = await _api.CreateAccountAsync();
        var food = await _api.CreateCategoryAsync("Food");
        await _api.CreateTransactionAsync(account.Id, food.Id, TransactionType.Expense, 12m, "2026-03-02");

        var response = await _api.PutAsync($"/api/categories/{food.Id}", new CategoryRequest("Food", TransactionType.Income));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    // ---------- transactions ----------

    [Fact]
    public async Task Transaction_is_created_with_signed_amount_and_names()
    {
        var account = await _api.CreateAccountAsync("Card");
        var food = await _api.CreateCategoryAsync("Food");

        var response = await _api.PostAsync("/api/transactions",
            new TransactionRequest(account.Id, food.Id, TransactionType.Expense, 19.99m, new DateOnly(2026, 3, 3), " Pizza ", "  "));

        var transaction = await _api.ReadAsync<TransactionResponse>(response, HttpStatusCode.Created);
        Assert.Equal(-19.99m, transaction.SignedAmount);
        Assert.Equal(19.99m, transaction.Amount);
        Assert.Equal("Card", transaction.AccountName);
        Assert.Equal("Food", transaction.CategoryName);
        Assert.Equal("Pizza", transaction.Description);
        Assert.Null(transaction.Notes);
        Assert.Equal("EUR", transaction.Currency);
        Assert.Equal($"/api/transactions/{transaction.Id}", response.Headers.Location?.AbsolutePath);
    }

    [Fact]
    public async Task Transaction_business_rules_are_validated()
    {
        var account = await _api.CreateAccountAsync();
        var salary = await _api.CreateCategoryAsync("Salary", TransactionType.Income);

        var response = await _api.PostAsync("/api/transactions",
            new TransactionRequest(account.Id, salary.Id, TransactionType.Expense, 1.005m, new DateOnly(2026, 3, 1), "Oops"));
        var problem = await _api.ReadAsync<ValidationProblemBody>(response, HttpStatusCode.BadRequest);
        Assert.Contains("CategoryId", problem.Errors.Keys);
        Assert.Contains("Amount", problem.Errors.Keys);

        var missing = await _api.PostAsync("/api/transactions",
            new TransactionRequest(999, 998, TransactionType.Expense, 1m, new DateOnly(2026, 3, 1), "Oops"));
        var missingProblem = await _api.ReadAsync<ValidationProblemBody>(missing, HttpStatusCode.BadRequest);
        Assert.Contains("AccountId", missingProblem.Errors.Keys);
        Assert.Contains("CategoryId", missingProblem.Errors.Keys);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task Non_positive_amounts_are_rejected(decimal amount)
    {
        var account = await _api.CreateAccountAsync();
        var response = await _api.PostAsync("/api/transactions",
            new TransactionRequest(account.Id, null, TransactionType.Expense, amount, new DateOnly(2026, 3, 1), "Zero"));
        var problem = await _api.ReadAsync<ValidationProblemBody>(response, HttpStatusCode.BadRequest);
        Assert.Contains("Amount", problem.Errors.Keys);
    }

    [Fact]
    public async Task List_supports_filters_search_and_paging()
    {
        var main = await _api.CreateAccountAsync("Main");
        var card = await _api.CreateAccountAsync("Card");
        var food = await _api.CreateCategoryAsync("Food");
        await _api.CreateTransactionAsync(main.Id, food.Id, TransactionType.Expense, 10m, "2026-02-27", "Bakery");
        await _api.CreateTransactionAsync(main.Id, food.Id, TransactionType.Expense, 20m, "2026-03-01", "Supermarket");
        await _api.CreateTransactionAsync(card.Id, null, TransactionType.Expense, 30m, "2026-03-05", "Cinema tickets");
        await _api.CreateTransactionAsync(main.Id, null, TransactionType.Income, 1000m, "2026-03-10", "Salary");

        var march = await _api.GetAsync<PagedResponse<TransactionResponse>>("/api/transactions?from=2026-03-01&to=2026-03-31");
        Assert.Equal(["Salary", "Cinema tickets", "Supermarket"], march.Items.Select(t => t.Description));

        var cardOnly = await _api.GetAsync<PagedResponse<TransactionResponse>>($"/api/transactions?accountId={card.Id}");
        Assert.Equal(["Cinema tickets"], cardOnly.Items.Select(t => t.Description));

        var food2 = await _api.GetAsync<PagedResponse<TransactionResponse>>($"/api/transactions?categoryId={food.Id}&type=Expense");
        Assert.Equal(2, food2.TotalCount);

        var search = await _api.GetAsync<PagedResponse<TransactionResponse>>("/api/transactions?search=MARKET");
        Assert.Equal(["Supermarket"], search.Items.Select(t => t.Description));

        var page2 = await _api.GetAsync<PagedResponse<TransactionResponse>>("/api/transactions?page=2&pageSize=3");
        Assert.Equal(4, page2.TotalCount);
        Assert.Equal(2, page2.TotalPages);
        Assert.Equal(["Bakery"], page2.Items.Select(t => t.Description));
    }

    [Theory]
    [InlineData("/api/transactions?pageSize=0")]
    [InlineData("/api/transactions?pageSize=500")]
    [InlineData("/api/transactions?page=0")]
    [InlineData("/api/transactions?from=2026-03-02&to=2026-03-01")]
    public async Task Invalid_list_parameters_return_400(string url)
    {
        var response = await _api.Http.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_query_value_types_return_400()
    {
        var response = await _api.Http.GetAsync("/api/transactions?from=yesterday", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Update_and_delete_transactions()
    {
        var account = await _api.CreateAccountAsync();
        var transaction = await _api.CreateTransactionAsync(account.Id, null, TransactionType.Expense, 5m, "2026-03-01", "Coffee");

        var updated = await _api.ReadAsync<TransactionResponse>(await _api.PutAsync($"/api/transactions/{transaction.Id}",
            new TransactionRequest(account.Id, null, TransactionType.Expense, 4.5m, new DateOnly(2026, 3, 2), "Coffee beans", "Arabica")));
        Assert.Equal(4.5m, updated.Amount);
        Assert.Equal("Arabica", updated.Notes);

        Assert.Equal(HttpStatusCode.NoContent, (await _api.DeleteAsync($"/api/transactions/{transaction.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.DeleteAsync($"/api/transactions/{transaction.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.PutAsync($"/api/transactions/{transaction.Id}",
            new TransactionRequest(account.Id, null, TransactionType.Expense, 1m, new DateOnly(2026, 3, 2), "x"))).StatusCode);
    }

    [Fact]
    public async Task Csv_export_is_filtered_escaped_and_safe()
    {
        var account = await _api.CreateAccountAsync("Main, joint");
        await _api.CreateTransactionAsync(account.Id, null, TransactionType.Expense, 12.5m, "2026-03-02", "Dinner \"Luigi's\"");
        await _api.CreateTransactionAsync(account.Id, null, TransactionType.Income, 100m, "2026-03-03", "=HYPERLINK(\"x\")");
        await _api.CreateTransactionAsync(account.Id, null, TransactionType.Expense, 1m, "2026-04-01", "April");

        var response = await _api.Http.GetAsync("/api/transactions/export.csv?from=2026-03-01&to=2026-03-31", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("transactions-20260301-20260331.csv", response.Content.Headers.ContentDisposition?.FileName);
        var lines = (await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).TrimEnd('\n').Split('\n');
        Assert.Equal("id,date,account,category,type,amount,currency,description,notes", lines[0]);
        Assert.Equal(3, lines.Length);
        Assert.Equal("1,2026-03-02,\"Main, joint\",,Expense,-12.50,EUR,\"Dinner \"\"Luigi's\"\"\",", lines[1]);
        Assert.Contains(",\"'=HYPERLINK(\"\"x\"\")\",", lines[2], StringComparison.Ordinal);
    }
}

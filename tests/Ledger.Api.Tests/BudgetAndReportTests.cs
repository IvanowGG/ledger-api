using System.Net;
using Ledger.Api.Contracts;
using Ledger.Api.Domain;
using Ledger.Api.Tests.Infrastructure;

namespace Ledger.Api.Tests;

public sealed class BudgetAndReportTests : IAsyncLifetime
{
    private readonly TestApi _api = TestApi.Create();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    /// <summary>Clock is 2026-03-15. Seeds Jan-Mar 2026 data in EUR plus one USD account.</summary>
    private async Task<(CategoryResponse Food, CategoryResponse Rent, CategoryResponse Fun, CategoryResponse Salary)> SeedAsync()
    {
        var main = await _api.CreateAccountAsync("Main", openingBalance: 500m);
        var usd = await _api.CreateAccountAsync("Travel", currency: "USD");
        var food = await _api.CreateCategoryAsync("Food");
        var rent = await _api.CreateCategoryAsync("Rent");
        var fun = await _api.CreateCategoryAsync("Fun");
        var salary = await _api.CreateCategoryAsync("Salary", TransactionType.Income);

        await _api.CreateTransactionAsync(main.Id, salary.Id, TransactionType.Income, 3000m, "2026-01-01");
        await _api.CreateTransactionAsync(main.Id, rent.Id, TransactionType.Expense, 1200m, "2026-01-02");
        await _api.CreateTransactionAsync(main.Id, food.Id, TransactionType.Expense, 250.40m, "2026-01-20");
        await _api.CreateTransactionAsync(main.Id, salary.Id, TransactionType.Income, 3000m, "2026-03-01");
        await _api.CreateTransactionAsync(main.Id, rent.Id, TransactionType.Expense, 1200m, "2026-03-02");
        await _api.CreateTransactionAsync(main.Id, food.Id, TransactionType.Expense, 180m, "2026-03-05");
        await _api.CreateTransactionAsync(main.Id, food.Id, TransactionType.Expense, 95.50m, "2026-03-12");
        await _api.CreateTransactionAsync(main.Id, fun.Id, TransactionType.Expense, 40m, "2026-03-13");
        await _api.CreateTransactionAsync(main.Id, null, TransactionType.Expense, 9.99m, "2026-03-14");
        // A different currency must never be mixed into EUR totals.
        await _api.CreateTransactionAsync(usd.Id, food.Id, TransactionType.Expense, 999m, "2026-03-10");
        return (food, rent, fun, salary);
    }

    // ---------- budgets ----------

    [Fact]
    public async Task Budget_progress_reports_ok_warning_and_over()
    {
        var (food, rent, fun, _) = await SeedAsync();
        var foodBudget = await _api.CreateBudgetAsync(food.Id, "2026-03", 250m);   // 275.50 spent -> over
        await _api.CreateBudgetAsync(rent.Id, "2026-03", 1250m);                   // 1200 -> 96% warning
        await _api.CreateBudgetAsync(fun.Id, "2026-03", 100m);                     // 40 -> ok

        Assert.Equal(275.50m, foodBudget.Spent);
        Assert.Equal(-25.50m, foodBudget.Remaining);
        Assert.Equal(110.2m, foodBudget.PercentUsed);
        Assert.Equal(BudgetState.Over, foodBudget.Status);

        var march = await _api.GetAsync<List<BudgetResponse>>("/api/budgets?month=2026-03");
        Assert.Equal(
            [("Food", BudgetState.Over), ("Fun", BudgetState.Ok), ("Rent", BudgetState.Warning)],
            march.Select(b => (b.CategoryName, b.Status)));
    }

    [Fact]
    public async Task Alerts_default_to_the_current_month_and_sort_by_usage()
    {
        var (food, rent, fun, _) = await SeedAsync();
        await _api.CreateBudgetAsync(food.Id, "2026-03", 250m);
        await _api.CreateBudgetAsync(rent.Id, "2026-03", 1250m);
        await _api.CreateBudgetAsync(fun.Id, "2026-03", 100m);
        await _api.CreateBudgetAsync(food.Id, "2026-01", 100m);

        var alerts = await _api.GetAsync<List<BudgetAlert>>("/api/budgets/alerts");

        Assert.Equal(["Food", "Rent"], alerts.Select(a => a.CategoryName));
        Assert.Equal("Food is over budget by 25.50 EUR (110.2% used).", alerts[0].Message);
        Assert.Equal("Rent has used 96% of its budget; 50.00 EUR left.", alerts[1].Message);

        var january = await _api.GetAsync<List<BudgetAlert>>("/api/budgets/alerts?month=2026-01");
        Assert.Equal(BudgetState.Over, Assert.Single(january).Status);
    }

    [Fact]
    public async Task Budgets_require_an_existing_expense_category_and_unique_month()
    {
        var (food, _, _, salary) = await SeedAsync();

        var income = await _api.PostAsync("/api/budgets", new BudgetRequest(salary.Id, "2026-03", 10m));
        Assert.Contains("CategoryId", (await _api.ReadAsync<ValidationProblemBody>(income, HttpStatusCode.BadRequest)).Errors.Keys);

        var badMonth = await _api.PostAsync("/api/budgets", new BudgetRequest(food.Id, "2026-13", 10m));
        Assert.Contains("Month", (await _api.ReadAsync<ValidationProblemBody>(badMonth, HttpStatusCode.BadRequest)).Errors.Keys);

        await _api.CreateBudgetAsync(food.Id, "2026-03", 10m);
        var duplicate = await _api.PostAsync("/api/budgets", new BudgetRequest(food.Id, "2026-03", 20m));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task Budgets_can_be_updated_and_deleted()
    {
        var (food, _, _, _) = await SeedAsync();
        var budget = await _api.CreateBudgetAsync(food.Id, "2026-03", 250m);

        var updated = await _api.ReadAsync<BudgetResponse>(
            await _api.PutAsync($"/api/budgets/{budget.Id}", new BudgetRequest(food.Id, "2026-03", 400m)));
        Assert.Equal(BudgetState.Ok, updated.Status);
        Assert.Equal(68.9m, updated.PercentUsed);

        Assert.Equal(HttpStatusCode.NoContent, (await _api.DeleteAsync($"/api/budgets/{budget.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Http.GetAsync($"/api/budgets/{budget.Id}", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Budgets_can_be_copied_to_another_month()
    {
        var (food, rent, fun, _) = await SeedAsync();
        await _api.CreateBudgetAsync(food.Id, "2026-02", 300m);
        await _api.CreateBudgetAsync(rent.Id, "2026-02", 1200m);
        await _api.CreateBudgetAsync(rent.Id, "2026-03", 1500m);   // already set in March: must be kept

        var response = await _api.PostAsync("/api/budgets/copy?from=2026-02&to=2026-03", new { });
        var result = await _api.ReadAsync<CopyBudgetsResponse>(response);

        Assert.Equal(1, result.Skipped);
        var copied = Assert.Single(result.Created);
        Assert.Equal(("Food", "2026-03", 300m, 275.50m), (copied.CategoryName, copied.Month, copied.Limit, copied.Spent));
        var march = await _api.GetAsync<List<BudgetResponse>>("/api/budgets?month=2026-03");
        Assert.Equal(1500m, march.Single(b => b.CategoryName == "Rent").Limit);
        Assert.DoesNotContain(march, b => b.CategoryName == fun.Name);
    }

    [Theory]
    [InlineData("/api/budgets/copy?from=2026-02")]
    [InlineData("/api/budgets/copy?from=2026-02&to=2026-02")]
    [InlineData("/api/budgets/copy?from=feb&to=2026-03")]
    public async Task Copy_validates_months(string url)
    {
        var response = await _api.PostAsync(url, new { });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---------- reports ----------

    [Fact]
    public async Task Monthly_report_defaults_to_last_six_months_in_default_currency()
    {
        await SeedAsync();

        var report = await _api.GetAsync<MonthlyReport>("/api/reports/monthly");

        Assert.Equal("EUR", report.Currency);
        Assert.Equal("2025-10", report.From);
        Assert.Equal("2026-03", report.To);
        Assert.Equal(6, report.Months.Count);
        Assert.Equal(new MonthlySummary("2026-01", 3000m, 1450.40m, 1549.60m), report.Months.Single(m => m.Month == "2026-01"));
        Assert.Equal(new MonthlySummary("2026-02", 0m, 0m, 0m), report.Months.Single(m => m.Month == "2026-02"));
        Assert.Equal(new MonthlySummary("2026-03", 3000m, 1525.49m, 1474.51m), report.Months.Single(m => m.Month == "2026-03"));
        Assert.Equal(3024.11m, report.Net);
    }

    [Fact]
    public async Task Monthly_report_can_target_another_currency()
    {
        await SeedAsync();

        var report = await _api.GetAsync<MonthlyReport>("/api/reports/monthly?from=2026-03&to=2026-03&currency=usd");

        Assert.Equal("USD", report.Currency);
        Assert.Equal(999m, Assert.Single(report.Months).Expenses);
    }

    [Fact]
    public async Task Category_report_shows_shares_and_uncategorised()
    {
        await SeedAsync();

        var report = await _api.GetAsync<CategoryReport>("/api/reports/categories");

        Assert.Equal(new DateOnly(2026, 3, 1), report.From);
        Assert.Equal(new DateOnly(2026, 3, 31), report.To);
        Assert.Equal(1525.49m, report.Total);
        Assert.Equal(["Rent", "Food", "Fun", "Uncategorised"], report.Categories.Select(c => c.CategoryName));
        var food = report.Categories[1];
        Assert.Equal(275.50m, food.Amount);
        Assert.Equal(18.1m, food.Share);
        Assert.Equal(2, food.TransactionCount);

        var income = await _api.GetAsync<CategoryReport>("/api/reports/categories?from=2026-01-01&to=2026-03-31&type=Income");
        Assert.Equal(6000m, Assert.Single(income.Categories).Amount);
    }

    [Fact]
    public async Task Category_month_matrix_and_csv()
    {
        await SeedAsync();

        var matrix = await _api.GetAsync<CategoryMonthReport>("/api/reports/category-months?from=2026-01&to=2026-03");
        Assert.Equal(["2026-01", "2026-02", "2026-03"], matrix.Months);
        var food = matrix.Categories.Single(c => c.CategoryName == "Food");
        Assert.Equal([250.40m, 0m, 275.50m], food.Months.Select(m => m.Amount));
        Assert.Equal(525.90m, food.Total);
        Assert.Equal("Rent", matrix.Categories[0].CategoryName);

        var csv = await _api.Http.GetStringAsync("/api/reports/category-months.csv?from=2026-01&to=2026-03", TestContext.Current.CancellationToken);
        var lines = csv.TrimEnd('\n').Split('\n');
        Assert.Equal("category,2026-01,2026-02,2026-03,total", lines[0]);
        Assert.Contains("Food,250.40,0.00,275.50,525.90", lines);
    }

    [Theory]
    [InlineData("/api/reports/monthly?from=2026-05&to=2026-01")]
    [InlineData("/api/reports/monthly?from=2020-01&to=2026-01")]
    [InlineData("/api/reports/monthly?from=March")]
    [InlineData("/api/reports/category-months?to=2026-13")]
    [InlineData("/api/reports/categories?from=2026-03-10&to=2026-03-01")]
    [InlineData("/api/budgets?month=03-2026")]
    [InlineData("/api/budgets/alerts?month=2026")]
    public async Task Invalid_ranges_return_400(string url)
    {
        var response = await _api.Http.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}

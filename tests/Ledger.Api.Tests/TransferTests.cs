using System.Net;
using Ledger.Api.Contracts;
using Ledger.Api.Domain;
using Ledger.Api.Tests.Infrastructure;

namespace Ledger.Api.Tests;

public sealed class TransferTests : IAsyncLifetime
{
    private readonly TestApi _api = TestApi.Create();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    private async Task<TransferResponse> TransferAsync(int from, int to, decimal amount, string date = "2026-03-10") =>
        await _api.ReadAsync<TransferResponse>(
            await _api.PostAsync("/api/transfers", new TransferRequest(from, to, amount, DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), " Move to savings ")),
            HttpStatusCode.Created);

    [Fact]
    public async Task Transfer_moves_money_between_accounts()
    {
        var main = await _api.CreateAccountAsync("Main", openingBalance: 1000m);
        var savings = await _api.CreateAccountAsync("Savings");

        var transfer = await TransferAsync(main.Id, savings.Id, 250.50m);

        Assert.Equal("Main", transfer.FromAccountName);
        Assert.Equal("Savings", transfer.ToAccountName);
        Assert.Equal(250.50m, transfer.Amount);
        Assert.Equal("Move to savings", transfer.Description);
        Assert.Equal(749.50m, (await _api.GetAsync<AccountResponse>($"/api/accounts/{main.Id}")).Balance);
        Assert.Equal(250.50m, (await _api.GetAsync<AccountResponse>($"/api/accounts/{savings.Id}")).Balance);

        var legs = await _api.GetAsync<PagedResponse<TransactionResponse>>("/api/transactions");
        Assert.All(legs.Items, leg => Assert.Equal(transfer.Id, leg.TransferId));
        Assert.Equal([-250.50m, 250.50m], legs.Items.Select(l => l.SignedAmount).Order());

        Assert.Equal(transfer, await _api.GetAsync<TransferResponse>($"/api/transfers/{transfer.Id}"));
        Assert.Equal([transfer.Id], (await _api.GetAsync<List<TransferResponse>>("/api/transfers")).Select(t => t.Id));
    }

    [Fact]
    public async Task Transfers_are_ignored_by_budgets_and_reports()
    {
        var main = await _api.CreateAccountAsync("Main", openingBalance: 1000m);
        var savings = await _api.CreateAccountAsync("Savings");
        var food = await _api.CreateCategoryAsync("Food");
        await _api.CreateTransactionAsync(main.Id, food.Id, TransactionType.Expense, 40m, "2026-03-05");
        await _api.CreateBudgetAsync(food.Id, "2026-03", 100m);
        await TransferAsync(main.Id, savings.Id, 500m);

        var monthly = await _api.GetAsync<MonthlyReport>("/api/reports/monthly?from=2026-03&to=2026-03");
        Assert.Equal(new MonthlySummary("2026-03", 0m, 40m, -40m), Assert.Single(monthly.Months));

        var categories = await _api.GetAsync<CategoryReport>("/api/reports/categories");
        Assert.Equal(["Food"], categories.Categories.Select(c => c.CategoryName));

        var budget = Assert.Single(await _api.GetAsync<List<BudgetResponse>>("/api/budgets"));
        Assert.Equal(40m, budget.Spent);
    }

    [Fact]
    public async Task Transfer_legs_cannot_be_edited_individually_and_delete_removes_both()
    {
        var main = await _api.CreateAccountAsync("Main", openingBalance: 100m);
        var savings = await _api.CreateAccountAsync("Savings");
        var transfer = await TransferAsync(main.Id, savings.Id, 60m);

        var put = await _api.PutAsync($"/api/transactions/{transfer.OutgoingTransactionId}",
            new TransactionRequest(main.Id, null, TransactionType.Expense, 1m, new DateOnly(2026, 3, 10), "x"));
        Assert.Contains(transfer.Id.ToString(), (await _api.ReadAsync<ProblemBody>(put, HttpStatusCode.Conflict)).Detail);
        Assert.Equal(HttpStatusCode.Conflict, (await _api.DeleteAsync($"/api/transactions/{transfer.IncomingTransactionId}")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await _api.DeleteAsync($"/api/transfers/{transfer.Id}")).StatusCode);
        Assert.Equal(100m, (await _api.GetAsync<AccountResponse>($"/api/accounts/{main.Id}")).Balance);
        Assert.Equal(0, (await _api.GetAsync<PagedResponse<TransactionResponse>>("/api/transactions")).TotalCount);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.DeleteAsync($"/api/transfers/{transfer.Id}")).StatusCode);
    }

    [Fact]
    public async Task Transfer_validation()
    {
        var eur = await _api.CreateAccountAsync("EUR account");
        var usd = await _api.CreateAccountAsync("USD account", currency: "USD");

        async Task<ValidationProblemBody> Invalid(TransferRequest request) =>
            await _api.ReadAsync<ValidationProblemBody>(await _api.PostAsync("/api/transfers", request), HttpStatusCode.BadRequest);

        var day = new DateOnly(2026, 3, 1);
        Assert.Contains("ToAccountId", (await Invalid(new TransferRequest(eur.Id, eur.Id, 5m, day, "Self"))).Errors.Keys);
        Assert.Contains("currency", (await Invalid(new TransferRequest(eur.Id, usd.Id, 5m, day, "FX"))).Errors["ToAccountId"][0]);
        Assert.Contains("FromAccountId", (await Invalid(new TransferRequest(999, eur.Id, 5m, day, "Ghost"))).Errors.Keys);
        Assert.Contains("Amount", (await Invalid(new TransferRequest(eur.Id, usd.Id, 0.001m, day, "Tiny"))).Errors.Keys);
        Assert.Contains("Amount", (await Invalid(new TransferRequest(eur.Id, usd.Id, 0m, day, "Zero"))).Errors.Keys);

        var missing = await _api.Http.GetAsync($"/api/transfers/{Guid.NewGuid()}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }
}

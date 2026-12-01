using System.Net;
using System.Net.Http.Json;
using System.Text;
using Ledger.Api.Contracts;
using Ledger.Api.Domain;
using Ledger.Api.Tests.Infrastructure;

namespace Ledger.Api.Tests;

public sealed class AccountTests : IAsyncLifetime
{
    private readonly TestApi _api = TestApi.Create();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => _api.DisposeAsync();

    [Fact]
    public async Task Create_returns_201_with_location_and_balance()
    {
        var response = await _api.PostAsync("/api/accounts", new AccountRequest("  Main  ", AccountType.Checking, "EUR", 150.25m));

        var account = await _api.ReadAsync<AccountResponse>(response, HttpStatusCode.Created);
        Assert.Equal("Main", account.Name);
        Assert.Equal(150.25m, account.Balance);
        Assert.Equal(0, account.TransactionCount);
        Assert.Equal(_api.Clock.GetUtcNow(), account.CreatedAt);
        Assert.Equal($"/api/accounts/{account.Id}", response.Headers.Location?.AbsolutePath);
    }

    [Fact]
    public async Task Balance_includes_income_and_expenses()
    {
        var account = await _api.CreateAccountAsync(openingBalance: 100m);
        await _api.CreateTransactionAsync(account.Id, null, TransactionType.Income, 50.10m, "2026-03-01");
        await _api.CreateTransactionAsync(account.Id, null, TransactionType.Expense, 20.05m, "2026-03-02");

        var reloaded = await _api.GetAsync<AccountResponse>($"/api/accounts/{account.Id}");
        Assert.Equal(130.05m, reloaded.Balance);
        Assert.Equal(2, reloaded.TransactionCount);

        var all = await _api.GetAsync<List<AccountResponse>>("/api/accounts");
        Assert.Equal(130.05m, Assert.Single(all).Balance);
    }

    [Fact]
    public async Task Money_is_serialised_without_floating_point_artifacts()
    {
        var account = await _api.CreateAccountAsync(openingBalance: 1000m);
        var json = await _api.Http.GetStringAsync($"/api/accounts/{account.Id}", TestContext.Current.CancellationToken);

        Assert.Contains("\"openingBalance\":1000,", json, StringComparison.Ordinal);
        Assert.Contains("\"balance\":1000,", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Create_validates_input()
    {
        var response = await _api.PostAsync("/api/accounts", new { name = "", type = "Cash", currency = "eur", openingBalance = 1.234m });

        var problem = await _api.ReadAsync<ValidationProblemBody>(response, HttpStatusCode.BadRequest);
        Assert.Contains("Name", problem.Errors.Keys);
        Assert.Contains("Currency", problem.Errors.Keys);
    }

    [Fact]
    public async Task Create_rejects_more_than_two_decimals()
    {
        var response = await _api.PostAsync("/api/accounts", new AccountRequest("Cash", AccountType.Cash, "EUR", 1.234m));

        var problem = await _api.ReadAsync<ValidationProblemBody>(response, HttpStatusCode.BadRequest);
        Assert.Contains("OpeningBalance", problem.Errors.Keys);
    }

    [Fact]
    public async Task Malformed_json_and_unknown_enums_return_400_problem_details()
    {
        var malformed = await _api.Http.PostAsync(
            "/api/accounts",
            new StringContent("{\"name\":", Encoding.UTF8, "application/json"),
            TestContext.Current.CancellationToken);
        var badEnum = await _api.PostAsync("/api/accounts", new { name = "X", type = "Bogus", currency = "EUR" });

        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        var problem = await _api.ReadAsync<ProblemBody>(badEnum, HttpStatusCode.BadRequest);
        Assert.Equal("Bad request", problem.Title);
        Assert.Equal("application/problem+json", badEnum.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Duplicate_names_conflict()
    {
        await _api.CreateAccountAsync("Savings");

        var response = await _api.PostAsync("/api/accounts", new AccountRequest("Savings", AccountType.Savings, "EUR"));

        var problem = await _api.ReadAsync<ProblemBody>(response, HttpStatusCode.Conflict);
        Assert.Contains("Savings", problem.Detail);
    }

    [Fact]
    public async Task Update_changes_fields_but_not_currency_once_used()
    {
        var account = await _api.CreateAccountAsync();
        var updated = await _api.ReadAsync<AccountResponse>(
            await _api.PutAsync($"/api/accounts/{account.Id}", new AccountRequest("Everyday", AccountType.Checking, "USD", 10m)));
        Assert.Equal("Everyday", updated.Name);
        Assert.Equal("USD", updated.Currency);

        await _api.CreateTransactionAsync(account.Id, null, TransactionType.Expense, 1m, "2026-03-01");
        var response = await _api.PutAsync($"/api/accounts/{account.Id}", new AccountRequest("Everyday", AccountType.Checking, "EUR", 10m));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Delete_is_blocked_while_transactions_exist()
    {
        var account = await _api.CreateAccountAsync();
        var transaction = await _api.CreateTransactionAsync(account.Id, null, TransactionType.Expense, 5m, "2026-03-01");

        Assert.Equal(HttpStatusCode.Conflict, (await _api.DeleteAsync($"/api/accounts/{account.Id}")).StatusCode);

        await _api.DeleteAsync($"/api/transactions/{transaction.Id}");
        Assert.Equal(HttpStatusCode.NoContent, (await _api.DeleteAsync($"/api/accounts/{account.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Http.GetAsync($"/api/accounts/{account.Id}", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Unknown_ids_return_404_problem()
    {
        var get = await _api.Http.GetAsync("/api/accounts/999", TestContext.Current.CancellationToken);
        var problem = await _api.ReadAsync<ProblemBody>(get, HttpStatusCode.NotFound);
        Assert.Equal("Account not found", problem.Title);

        Assert.Equal(HttpStatusCode.NotFound, (await _api.PutAsync("/api/accounts/999", new AccountRequest("X", AccountType.Cash, "EUR"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.DeleteAsync("/api/accounts/999")).StatusCode);
    }

    [Fact]
    public async Task Health_and_openapi_are_available()
    {
        var health = await _api.Http.GetStringAsync("/health", TestContext.Current.CancellationToken);
        Assert.Equal("Healthy", health);

        var document = await _api.Http.GetFromJsonAsync<OpenApiDocument>("/openapi/v1.json", TestContext.Current.CancellationToken);
        Assert.NotNull(document);
        Assert.Equal("Ledger API", document.Info.Title);
        Assert.Equal("1.1.0", document.Info.Version);
        Assert.Contains("/api/transfers", document.Paths.Keys);
        Assert.Contains("/api/transactions/export.csv", document.Paths.Keys);
        Assert.Contains("/api/budgets/alerts", document.Paths.Keys);
        Assert.Contains("/api/reports/category-months", document.Paths.Keys);
    }

    private sealed record OpenApiInfo(string Title, string Version);

    private sealed record OpenApiDocument(OpenApiInfo Info, Dictionary<string, object> Paths);
}

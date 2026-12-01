using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ledger.Api.Contracts;
using Ledger.Api.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace Ledger.Api.Tests.Infrastructure;

/// <summary>
/// Boots the real API in memory against a private, shared-cache in-memory SQLite database
/// and a controllable clock. Each instance is fully isolated.
/// </summary>
public sealed class TestApi : WebApplicationFactory<Program>
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _connectionString = $"Data Source=ledger-test-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
    private SqliteConnection? _keepAlive;

    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 3, 15, 10, 0, 0, TimeSpan.Zero));

    public HttpClient Http { get; private set; } = null!;

    public static TestApi Create()
    {
        var api = new TestApi();
        // The in-memory database lives as long as one connection to it stays open.
        api._keepAlive = new SqliteConnection(api._connectionString);
        api._keepAlive.Open();
        api.Http = api.CreateClient();
        return api;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Ledger", _connectionString);
        builder.UseSetting("Ledger:DefaultCurrency", "EUR");
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
        });
    }

    public override async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await base.DisposeAsync();
        if (_keepAlive is not null)
        {
            await _keepAlive.DisposeAsync();
        }
    }

    // ---------- helpers ----------

    public async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == expected, $"Expected {(int)expected} but got {(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<T>(body, Json)!;
    }

    public async Task<T> GetAsync<T>(string url) =>
        await ReadAsync<T>(await Http.GetAsync(url, TestContext.Current.CancellationToken));

    public async Task<HttpResponseMessage> PostAsync(string url, object body) =>
        await Http.PostAsJsonAsync(url, body, Json, TestContext.Current.CancellationToken);

    public async Task<HttpResponseMessage> PutAsync(string url, object body) =>
        await Http.PutAsJsonAsync(url, body, Json, TestContext.Current.CancellationToken);

    public async Task<HttpResponseMessage> DeleteAsync(string url) =>
        await Http.DeleteAsync(url, TestContext.Current.CancellationToken);

    public async Task<AccountResponse> CreateAccountAsync(string name = "Main", string currency = "EUR", decimal openingBalance = 0) =>
        await ReadAsync<AccountResponse>(
            await PostAsync("/api/accounts", new AccountRequest(name, AccountType.Checking, currency, openingBalance)),
            HttpStatusCode.Created);

    public async Task<CategoryResponse> CreateCategoryAsync(string name, TransactionType kind = TransactionType.Expense) =>
        await ReadAsync<CategoryResponse>(
            await PostAsync("/api/categories", new CategoryRequest(name, kind)),
            HttpStatusCode.Created);

    public async Task<TransactionResponse> CreateTransactionAsync(
        int accountId, int? categoryId, TransactionType type, decimal amount, string date, string description = "Test") =>
        await ReadAsync<TransactionResponse>(
            await PostAsync("/api/transactions", new TransactionRequest(accountId, categoryId, type, amount, DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), description)),
            HttpStatusCode.Created);

    public async Task<BudgetResponse> CreateBudgetAsync(int categoryId, string month, decimal limit) =>
        await ReadAsync<BudgetResponse>(
            await PostAsync("/api/budgets", new BudgetRequest(categoryId, month, limit)),
            HttpStatusCode.Created);
}

/// <summary>Shape of an RFC 9457 validation problem response.</summary>
public sealed record ValidationProblemBody(string Title, int Status, Dictionary<string, string[]> Errors);

/// <summary>Shape of an RFC 9457 problem response.</summary>
public sealed record ProblemBody(string Title, int Status, string? Detail);

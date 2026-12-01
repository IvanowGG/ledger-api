using System.Text.Json.Serialization;
using Ledger.Api;
using Ledger.Api.Data;
using Ledger.Api.Endpoints;
using Ledger.Api.Services;

// `dotnet Ledger.Api.dll --healthcheck` probes the running server; used by the Docker HEALTHCHECK
// because the slim ASP.NET image ships without curl or wget.
if (args.Contains("--healthcheck"))
{
    return await HealthProbe.RunAsync(Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS") ?? "8080");
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddLedgerDatabase(builder.Configuration);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddOptions<LedgerOptions>()
    .BindConfiguration(LedgerOptions.SectionName)
    .Validate(o => o.DefaultCurrency.Length == 3 && o.DefaultCurrency.All(char.IsAsciiLetterUpper), "Ledger:DefaultCurrency must be a 3-letter ISO code")
    .Validate(o => o.WarningThreshold is > 0 and <= 1, "Ledger:WarningThreshold must be between 0 and 1")
    .ValidateOnStart();
builder.Services.AddScoped<SpendingService>();
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<BadRequestExceptionHandler>();
// Always surface binding failures as exceptions so they get a consistent problem-details body.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
builder.Services.AddValidation();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi(options =>
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "Ledger API";
        document.Info.Version = typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        document.Info.Description =
            "Personal finance API: accounts, categories, transactions, transfers, monthly budgets with alerts, and reports.";
        return Task.CompletedTask;
    }));
builder.Services.AddHealthChecks().AddDbContextCheck<LedgerDbContext>("database");

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    await app.MigrateDatabaseAsync();
}

app.MapOpenApi();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/openapi/v1.json", "Ledger API v1");
    options.RoutePrefix = "swagger";
    options.DocumentTitle = "Ledger API";
});

app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();
app.MapHealthChecks("/health");

app.MapAccountEndpoints();
app.MapCategoryEndpoints();
app.MapTransactionEndpoints();
app.MapTransferEndpoints();
app.MapBudgetEndpoints();
app.MapReportEndpoints();

await app.RunAsync();
return 0;

/// <summary>Entry point marker used by WebApplicationFactory in the tests.</summary>
public partial class Program;

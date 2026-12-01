using Ledger.Api.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddLedgerDatabase(builder.Configuration);

var app = builder.Build();

await app.MigrateDatabaseAsync();

app.MapOpenApi();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

await app.RunAsync();

/// <summary>Entry point marker used by WebApplicationFactory in the tests.</summary>
public partial class Program;

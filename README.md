<div align="center">

# 💶 Ledger API

**A personal finance REST API on ASP.NET Core 10 minimal APIs: accounts, categories, transactions, transfers,<br>monthly budgets with over-budget alerts, and spending reports with CSV export.**

[![CI](https://github.com/IvanowGG/ledger-api/actions/workflows/ci.yml/badge.svg)](https://github.com/IvanowGG/ledger-api/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/IvanowGG/ledger-api?sort=semver)](https://github.com/IvanowGG/ledger-api/releases)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![EF Core](https://img.shields.io/badge/EF%20Core-SQLite-003B57?logo=sqlite&logoColor=white)
![OpenAPI](https://img.shields.io/badge/OpenAPI-3.1-6BA539?logo=openapiinitiative&logoColor=white)
![Docker](https://img.shields.io/badge/Docker-ready-2496ED?logo=docker&logoColor=white)

<img src="docs/screenshots/terminal-demo.png" alt="Budget alerts, a category report and a CSV export from the Ledger API" width="820">

</div>

## Features

- **Accounts** (checking, savings, credit card, cash, investment) with a **live balance**: opening balance plus income minus expenses, computed in SQL.
- **Categories** for expenses and income, with optional colours.
- **Transactions**: full CRUD with filters (date range, account, category, type, free-text search), paging, and **CSV export**. Exported fields are RFC 4180 quoted and protected against spreadsheet formula injection.
- **Transfers** between accounts in the same currency. Each transfer is stored as two linked transactions, so balances stay correct, and budgets and reports ignore it because it is neither spending nor income.
- **Monthly budgets** per expense category, showing spent, remaining and percentage used, with an **`Ok` / `Warning` / `Over`** status.
- **Budget rollover**: `POST /api/budgets/copy?from=2026-03&to=2026-04` copies a month's budgets and skips categories that are already set.
- **Over-budget alerts** (`/api/budgets/alerts`) with readable messages, sorted by urgency.
- **Reports**: income, expenses and net per month; totals and shares per category; a category-by-month matrix (JSON or CSV).
- **Correct money handling**: amounts are stored as integer **minor units** (cents), so sums never pick up floating-point errors, and inputs with more than two decimals are rejected.
- **Validation and errors**: data-annotation validation (.NET 10 `AddValidation`) plus business rules (for example, a category's kind must match the transaction type). Every error, including malformed JSON, is an RFC 9457 **problem details** response.
- **OpenAPI 3.1** document at `/openapi/v1.json` and **Swagger UI** at `/swagger`.
- **Operations**: EF Core migrations applied on startup, `/health` with a database check, a non-root Docker image with a built-in health probe, and docker-compose.

## Quick start

```bash
git clone https://github.com/IvanowGG/ledger-api.git && cd ledger-api
docker compose up -d --build              # API on http://localhost:8080
scripts/seed-demo.sh http://localhost:8080   # optional: load a month of demo data
```

Then open <http://localhost:8080/swagger>.

## Installation

| Option | How |
| --- | --- |
| **Docker Compose** | `cp .env.example .env` (optional), then `docker compose up -d --build`. Data is kept in the `ledger-data` volume. |
| **Docker image** | `docker run -d -p 8080:8080 -v ledger-data:/data ghcr.io/ivanowgg/ledger-api:latest` |
| **Release zip** | Download `ledger-api-vX.Y.Z.zip` from [Releases](https://github.com/IvanowGG/ledger-api/releases) and run `dotnet Ledger.Api.dll` (needs the ASP.NET Core 10 runtime). |
| **From source** | `dotnet run --project src/Ledger.Api` (.NET 10 SDK). Listens on <http://localhost:5032>. |

## Usage

The responses below are real output from a local run (demo data from `scripts/seed-demo.sh`).

**Create an account, a category and a transaction**

```bash
curl -X POST http://localhost:8080/api/accounts -H "Content-Type: application/json" \
  -d '{"name":"Main","type":"Checking","currency":"EUR","openingBalance":1000}'
curl -X POST http://localhost:8080/api/categories -H "Content-Type: application/json" \
  -d '{"name":"Groceries","kind":"Expense","color":"#22c55e"}'
curl -X POST http://localhost:8080/api/transactions -H "Content-Type: application/json" \
  -d '{"accountId":1,"categoryId":1,"type":"Expense","amount":84.35,"date":"2026-11-03","description":"Weekly shop"}'
```

```json
{
  "id": 2, "accountId": 1, "accountName": "Main", "categoryId": 1, "categoryName": "Groceries",
  "type": "Expense", "amount": 84.35, "signedAmount": -84.35, "currency": "EUR",
  "date": "2026-11-03", "description": "Weekly shop", "notes": null
}
```

**Set a budget and check it**

```bash
curl -X POST http://localhost:8080/api/budgets -H "Content-Type: application/json" \
  -d '{"categoryId":1,"month":"2026-11","limit":100}'
```

```json
{ "id": 1, "categoryId": 1, "categoryName": "Groceries", "month": "2026-11", "limit": 100,
  "spent": 84.35, "remaining": 15.65, "percentUsed": 84.4, "status": "Warning" }
```

**Alerts for a month** (`GET /api/budgets/alerts?month=2026-11`)

```json
[
  { "budgetId": 2, "categoryName": "Dining out", "month": "2026-11", "limit": 120, "spent": 142.6,
    "percentUsed": 118.8, "status": "Over", "message": "Dining out is over budget by 22.60 EUR (118.8% used)." },
  { "budgetId": 1, "categoryName": "Groceries", "month": "2026-11", "limit": 300, "spent": 272.85,
    "percentUsed": 91.0, "status": "Warning", "message": "Groceries has used 91% of its budget; 27.15 EUR left." }
]
```

**Monthly report** (`GET /api/reports/monthly?from=2026-10&to=2026-11`)

```json
{
  "currency": "EUR", "from": "2026-10", "to": "2026-11",
  "months": [
    { "month": "2026-10", "income": 0, "expenses": 0, "net": 0 },
    { "month": "2026-11", "income": 3200, "expenses": 84.35, "net": 3115.65 }
  ],
  "totalIncome": 3200, "totalExpenses": 84.35, "net": 3115.65
}
```

**CSV export** (`GET /api/transactions/export.csv?from=2026-11-01&to=2026-11-30`)

```csv
id,date,account,category,type,amount,currency,description,notes
1,2026-11-01,Main,Salary,Income,3200.00,EUR,November salary,
2,2026-11-03,Main,Groceries,Expense,-84.35,EUR,"Weekly shop, ""Lidl""",
```

**Move money between accounts**

```bash
curl -X POST http://localhost:8080/api/transfers -H "Content-Type: application/json"   -d '{"fromAccountId":1,"toAccountId":2,"amount":200,"date":"2026-11-20","description":"Pay off card"}'
```

```json
{
  "id": "01a22f93-19a1-758a-ac66-9a449fc463cf", "fromAccountId": 1, "fromAccountName": "Main account",
  "toAccountId": 2, "toAccountName": "Credit card", "amount": 200, "currency": "EUR",
  "date": "2026-11-20", "description": "Pay off card", "outgoingTransactionId": 10, "incomingTransactionId": 11
}
```

**Errors** are problem details:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": { "CategoryId": ["Category 1 is an expense category and cannot be used for an income."] }
}
```

## API reference

Full interactive reference: **`/swagger`**. Raw OpenAPI 3.1 document: **`/openapi/v1.json`**.

| Area | Endpoints |
| --- | --- |
| Accounts | `GET/POST /api/accounts`, `GET/PUT/DELETE /api/accounts/{id}` (delete returns `409` while transactions exist) |
| Categories | `GET /api/categories?kind=Expense`, `POST`, `GET/PUT/DELETE /api/categories/{id}` |
| Transactions | `GET /api/transactions?from&to&accountId&categoryId&type&search&page&pageSize`, `POST`, `GET/PUT/DELETE /api/transactions/{id}`, `GET /api/transactions/export.csv?...` |
| Transfers | `GET/POST /api/transfers`, `GET/DELETE /api/transfers/{id}` (deletes both legs; legs can't be edited via `/api/transactions`, `409`) |
| Budgets | `GET /api/budgets?month=yyyy-MM`, `POST`, `GET/PUT/DELETE /api/budgets/{id}`, `GET /api/budgets/alerts?month=yyyy-MM`, `POST /api/budgets/copy?from=yyyy-MM&to=yyyy-MM` |
| Reports | `GET /api/reports/monthly?from=yyyy-MM&to=yyyy-MM&currency=EUR`, `GET /api/reports/categories?from=yyyy-MM-dd&to=yyyy-MM-dd&type=Expense`, `GET /api/reports/category-months?from&to` (`.csv` variant too) |
| System | `GET /health`, `GET /openapi/v1.json`, `GET /swagger` |

Rules worth knowing:

- Amounts are positive with at most two decimals. `type` (`Expense` or `Income`) gives the direction, and responses also include `signedAmount`.
- Budgets and the default report currency use `Ledger:DefaultCurrency`. Reports never mix currencies; pass `currency=USD` to report on USD accounts.
- Budget status is `Warning` from 80% of the limit (configurable) and `Over` above 100%.
- Report ranges are limited to 36 months. The defaults are the last 6 months for `monthly` and the current month for `categories`.

## Configuration

Standard ASP.NET Core configuration: `appsettings.json` or environment variables (use `__` for nesting).

| Setting | Env var | Default | Description |
| --- | --- | --- | --- |
| `ConnectionStrings:Ledger` | `ConnectionStrings__Ledger` | `Data Source=ledger.db` (`/data/ledger.db` in Docker) | SQLite connection string. |
| `Ledger:DefaultCurrency` | `Ledger__DefaultCurrency` | `EUR` | ISO 4217 code for budgets and default reports. Checked at startup. |
| `Ledger:WarningThreshold` | `Ledger__WarningThreshold` | `0.8` | Share of a budget (0-1) from which it counts as `Warning`. |
| `Database:MigrateOnStartup` | `Database__MigrateOnStartup` | `true` | Apply EF Core migrations at startup. |
| `ASPNETCORE_HTTP_PORTS` | same | `8080` in Docker | HTTP port. |

docker-compose reads `PORT`, `DEFAULT_CURRENCY` and `WARNING_THRESHOLD` from `.env` (see `.env.example`).

## Screenshots

| Swagger UI | Alerts, reports and CSV from the terminal |
| --- | --- |
| <img src="docs/screenshots/swagger-ui.png" alt="Swagger UI for the Ledger API" width="420"> | <img src="docs/screenshots/terminal-demo.png" alt="curl session showing alerts, a category report and CSV" width="420"> |

## Architecture

```
src/Ledger.Api/
├── Program.cs                 # composition root: DI, problem details, validation, OpenAPI, endpoints
├── Domain/                    # entities, Money (minor units), YearMonth
├── Data/                      # LedgerDbContext, migrations, startup migration
├── Contracts/                 # request/response records with validation attributes
├── Endpoints/                 # one static class per feature (MapGroup + TypedResults)
│   ├── AccountEndpoints.cs    ├── CategoryEndpoints.cs   ├── TransactionEndpoints.cs
│   ├── TransferEndpoints.cs   ├── BudgetEndpoints.cs     ├── ReportEndpoints.cs
│   └── Problems.cs, Csv.cs, BadRequestExceptionHandler.cs
├── Services/SpendingService.cs  # SQL GROUP BY (category, month, type) shared by budgets and reports
└── HealthProbe.cs             # `--healthcheck` mode for the container
tests/Ledger.Api.Tests/        # xUnit v3 + WebApplicationFactory integration tests, unit tests
```

Design notes:

- **Minimal APIs with `TypedResults`** give compile-time-checked responses and an accurate OpenAPI document.
- **Integer minor units** in the database let SQLite do exact `SUM`s. Conversion to `decimal` happens only at the edges.
- **Aggregations run in SQL** (`GROUP BY CategoryId, year, month, type`). Budgets, alerts and every report reuse one query.
- **Deterministic tests**: each test class boots the real app against its own in-memory SQLite database, with a `FakeTimeProvider`.

## Development

```bash
dotnet build -warnaserror        # analyzers + code style enforced, warnings are errors
dotnet format --verify-no-changes
dotnet test                      # 75 xUnit tests (Microsoft.Testing.Platform)
dotnet test -- --coverage --coverage-output-format cobertura
dotnet tool restore && dotnet ef migrations add <Name> -p src/Ledger.Api -o Data/Migrations
```

CI runs the format check, a warnings-as-errors build, the tests with coverage, and a Docker build on every push and pull request. Tagging `v*` publishes a multi-arch image to GHCR and a GitHub Release with a framework-dependent zip.

## Roadmap

- [ ] Authentication (JWT or API keys) and multiple users
- [ ] Recurring transactions (rent, subscriptions)
- [x] Transfers between accounts (v1.1.0)
- [ ] CSV/OFX bank statement import
- [ ] Multi-currency reports with exchange rates
- [ ] PostgreSQL provider option

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE) © Ivailo Ivanov

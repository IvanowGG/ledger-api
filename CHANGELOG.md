# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.2.0] - 2026-12-01

### Added

- `POST /api/budgets/copy?from=yyyy-MM&to=yyyy-MM` copies a month's budgets to another month. Categories that already have a budget there are skipped and counted in the response.

### Changed

- Release workflow: release-notes step passes actionlint/shellcheck cleanly.

## [1.1.0] - 2026-12-01

### Added

- `/api/transfers` to move money between two accounts in the same currency (create, list, get, delete).
- `transferId` on transactions. Transfer legs are excluded from budgets, alerts and reports, and can only be changed through `/api/transfers`.
- `AddTransfers` EF Core migration. v1.0.0 databases upgrade automatically on startup (verified with a Docker volume).
- The OpenAPI document version now follows the assembly version.

### Fixed

- Money values are computed client-side, so JSON no longer shows float artifacts such as `1000.0`.

## [1.0.0] - 2026-12-01

### Added

- Accounts CRUD with live balances (opening balance + income - expenses).
- Expense and income categories with optional colours.
- Transactions CRUD with date, account, category, type and text filters, paging and CSV export (RFC 4180, formula-injection safe).
- Monthly budgets per expense category with spent, remaining, percentage and `Ok`/`Warning`/`Over` status.
- Over-budget alerts endpoint with readable messages.
- Reports: monthly income/expenses/net, per-category totals and shares, category-by-month matrix (JSON and CSV).
- Money stored as integer minor units; inputs with more than two decimals are rejected.
- Data-annotation validation, business-rule validation and RFC 9457 problem details for every error, including malformed JSON.
- OpenAPI 3.1 document and Swagger UI.
- EF Core SQLite migrations applied at startup; `/health` with database check.
- Multi-stage, non-root Docker image with a built-in health probe; docker-compose; demo data script.
- 66 xUnit v3 tests (WebApplicationFactory integration tests and unit tests).
- GitHub Actions for CI (format, build, tests, Docker) and tagged releases (GHCR image + zip).

[Unreleased]: https://github.com/IvanowGG/ledger-api/compare/v1.2.0...HEAD
[1.2.0]: https://github.com/IvanowGG/ledger-api/compare/v1.1.0...v1.2.0
[1.1.0]: https://github.com/IvanowGG/ledger-api/compare/v1.0.0...v1.1.0
[1.0.0]: https://github.com/IvanowGG/ledger-api/releases/tag/v1.0.0

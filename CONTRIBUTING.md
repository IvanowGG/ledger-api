# Contributing to Ledger API

Thanks for helping out!

## Setup

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download).
2. `dotnet tool restore` (installs `dotnet-ef` from the local tool manifest).
3. `dotnet run --project src/Ledger.Api`, then open <http://localhost:5032/swagger>.

## Making changes

- **Endpoints** live in `src/Ledger.Api/Endpoints`, one static class per feature. Return `TypedResults` so the OpenAPI document stays accurate.
- **Request shapes** go in `Contracts/` with data-annotation attributes. Rules that need the database are checked in the endpoint and returned as validation problems.
- **Money** is always stored in minor units (`long`). Convert with `Money.ToMinor` / `Money.FromMinor`.
- **Schema changes** need a migration: `dotnet ef migrations add <Name> -p src/Ledger.Api -o Data/Migrations`.
- **Tests**: add integration tests using `TestApi` (an isolated in-memory database and a fake clock per test class).

## Before opening a pull request

```bash
dotnet format --verify-no-changes
dotnet build -warnaserror
dotnet test
```

Update `CHANGELOG.md` under `[Unreleased]` and use [Conventional Commits](https://www.conventionalcommits.org/)
(`feat:`, `fix:`, `docs:`, `test:`...).

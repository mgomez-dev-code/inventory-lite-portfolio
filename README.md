# Inventory Lite

[![CI](https://github.com/mgomez-dev-code/inventory-lite-portfolio/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/mgomez-dev-code/inventory-lite-portfolio/actions/workflows/ci.yml)
![.NET](https://img.shields.io/badge/.NET-10-512BD4)
![React](https://img.shields.io/badge/React-19-61DAFB)
![TypeScript](https://img.shields.io/badge/TypeScript-6-3178C6)
![Vite](https://img.shields.io/badge/Vite-8-646CFF)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-18-4169E1)
![Playwright](https://img.shields.io/badge/Testing-Playwright-2EAD33)
[![Deploy](https://img.shields.io/badge/Deploy-Azure-0078D4)](https://brave-forest-0309a7810.3.azurestaticapps.net)
[![License](https://img.shields.io/badge/License-MIT-yellow)](LICENSE)

A full-stack inventory application for a small shop or stockroom. Create products, record stock receipts and issues, inspect movement history, and explore inventory through a dashboard and an interactive table.

**Live demo: [https://brave-forest-0309a7810.3.azurestaticapps.net](https://brave-forest-0309a7810.3.azurestaticapps.net)**

The project demonstrates practical Clean Architecture, transactional PostgreSQL consistency, accessible React workflows, and automated tests across application layers.

## Features

- Product creation, details, and descriptive editing with immutable SKU and identity.
- Stock In and Stock Out with insufficient-stock protection and immutable movement history.
- Dashboard totals for products, low stock, out of stock, and normalized categories.
- Case-insensitive name/SKU search, six column filters, and stable single-column sorting.
- Keyboard-accessible controls, validation, pending states, and recovery from failed or uncertain saves.
- Explicit database migrations and optional local demo data.

## Live deployment

The React application is hosted on **Azure Static Web Apps Free**. It calls an **ASP.NET Core API on Azure App Service Linux F1**, which now persists data in **Aiven PostgreSQL 18.7 Free** following the completed migration from Neon. The frontend calls the API directly over HTTPS; application CORS configuration restricts permitted browser origins. Database credentials remain on the API side, with least-privilege database access and separate demo and reference databases.

The live application is an anonymous, shared demonstration. Changes are visible to other visitors and are discarded by a daily transactional reset managed externally. An external keep-alive runs every 30 minutes. Do not enter personal or confidential information. Free-tier cold starts, shared request limits, data-capacity limits, and reset interruptions can affect availability; reset timing is best effort. The demo is a single-shop workflow without authentication, multi-tenancy, or production availability guarantees.

Initial inventory response times of approximately **2–3 seconds** have been observed; performance is not guaranteed. **Zero infrastructure charges were observed on December 29, 2026**.

Deployment and demo maintenance are managed separately. This public repository provides an independent local setup and continuous integration; it does not deploy, reset, or administer the live environment.

## Screenshots

Inventory dashboard and product table:

![Inventory overview](docs/screenshots/inventory-overview.png)

Search and filtering:

![Inventory filtered by search](docs/screenshots/inventory-filtering.png)

Product details and movement history:

![Product details and movement history](docs/screenshots/product-details.png)

Screenshots show sample demo data; current shared inventory may differ.

## Technology and architecture

| Area | Technology |
| --- | --- |
| Backend | .NET 10, ASP.NET Core controllers, EF Core 10, Npgsql, PostgreSQL 18 |
| Frontend | React 19, TypeScript, Vite, AG Grid Community |
| Testing | xUnit, PostgreSQL integration tests, Vitest, React Testing Library, Playwright Chromium |
| CI | GitHub Actions with a disposable local PostgreSQL service |

```text
src/InventoryLite.Domain          Entities, normalization, and business rules
src/InventoryLite.Application     Use cases and repository/session interfaces
src/InventoryLite.Infrastructure  EF mappings, migrations, repositories, transactions
src/InventoryLite.Api             HTTP contracts, controllers, composition, errors
frontend/                        React application and frontend/browser tests
tests/                           Backend tests and isolated database/browser support
```

Application depends on Domain. Infrastructure implements Application interfaces using Domain entities. API composes the layers and delegates workflows to application services. Focused repositories and a stock-posting session keep persistence concerns outside the use cases.

Stock writes use PostgreSQL transactions and consistent table-lock ordering before balance checks, preventing concurrent issues from overspending stock. Reads use persisted inventory; startup never silently migrates or seeds the database.

## Business rules

- Names, SKUs, and categories are required and trimmed. SKU uniqueness is case-insensitive; SKU cannot be edited.
- Prices are nonnegative with at most two decimal places and are stored as integer cents. Thresholds are nonnegative integers.
- Movement quantities are positive whole numbers. Stock cannot fall below zero; movement timestamps are assigned by the server in UTC.
- Zero stock is Out of Stock; positive stock at or below its threshold is Low Stock; higher stock is In Stock.
- Movements cannot be edited or deleted. Product deletion is unsupported.
- API contracts reject unsupported fields and return Problem Details for errors. Writes are not automatically retried after uncertain responses.

## Local setup

Prerequisites: .NET SDK **10.0.403** (see [global.json](global.json)), Node.js **22.23.5** (the CI version), npm, and a local PostgreSQL **18** server. Backend and frontend dependencies are pinned in project files and [package-lock.json](frontend/package-lock.json). Local PostgreSQL can be installed natively; Docker is not required.

The commands below use PowerShell from the repository root. On Windows use `npm.cmd` and `npx.cmd`; on other platforms use `npm` and `npx`.

### 1. Create local databases and roles

On a fresh local PostgreSQL instance, use an administrator session in `psql`. Enter passwords through its interactive prompts:

```sql
CREATE ROLE inventory_app LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION;
\password inventory_app
CREATE DATABASE inventory_lite OWNER inventory_app;
CREATE ROLE inventory_test LOGIN CREATEDB NOSUPERUSER NOCREATEROLE NOREPLICATION;
\password inventory_test
```

The application role owns only its local application database and can apply migrations. The test role needs access to the `postgres` maintenance database and CREATEDB permission. Do not use deployed database credentials for local tests.

### 2. Configure the application connection

Enter an Npgsql connection string using this shape, with your own local password:

```text
Host=127.0.0.1;Port=5432;Database=inventory_lite;Username=inventory_app;Password=<local-password>
```

```powershell
$appConnection = Read-Host 'Local application connection string' -AsSecureString
$env:ConnectionStrings__Inventory = [System.Net.NetworkCredential]::new('', $appConnection).Password
Remove-Variable appConnection
```

The setting applies to the current shell and its child processes. Keep credentials out of source files, command-line arguments, and frontend variables.

### 3. Install, build, and initialize

```powershell
dotnet restore InventoryLite.sln
dotnet tool restore
dotnet build InventoryLite.sln --configuration Debug --no-restore
Push-Location frontend
try { npm.cmd ci } finally { Pop-Location }
dotnet run --project src/InventoryLite.Api --no-build -- --initialize-database
```

Initialization applies the included EF migrations to the configured local database. Optional sample data requires an initialized, empty database and Development mode:

```powershell
dotnet run --project src/InventoryLite.Api --no-build -- --environment Development --seed-demo
```

Seeding refuses a nonempty database. Initialization and seeding are separate commands; normal startup performs neither.

### 4. Run the application

In the configured application shell:

```powershell
dotnet run --project src/InventoryLite.Api --no-build
```

In a second shell, from the repository root:

```powershell
Set-Location frontend
npm.cmd run dev
```

Open **http://127.0.0.1:5173**. The API launch profile uses **http://127.0.0.1:5080**, and Vite proxies `/api` to it. Leave `VITE_API_BASE_URL` unset for this local setup. An explicit direct API origin is public build-time configuration and requires matching API `Cors__AllowedOrigins__0` configuration; never put secrets in `VITE_*` variables.

## Automated testing

Database tests require a separate local fixture connection, targeting the `postgres` maintenance database:

```text
Host=127.0.0.1;Port=5432;Database=postgres;Username=inventory_test;Password=<local-test-password>;Multiplexing=false
```

```powershell
$testConnection = Read-Host 'Local test connection string' -AsSecureString
$env:INVENTORY_TEST_POSTGRES = [System.Net.NetworkCredential]::new('', $testConnection).Password
Remove-Variable testConnection
dotnet test InventoryLite.sln --configuration Debug --no-build --no-restore
```

The Debug build from setup is required. Fixtures accept only loopback PostgreSQL connections, create separate randomly named databases, and clean up their owned databases. Without `INVENTORY_TEST_POSTGRES`, database-backed tests are skipped; an invalid configured connection fails. Abrupt process termination can leave test databases requiring inspection.

From `frontend`, in the same test environment:

```powershell
npm.cmd run typecheck
npm.cmd run lint
npm.cmd run test -- --run
npm.cmd run build
npx.cmd playwright install chromium
npm.cmd run test:e2e
npm.cmd run test:demo
```

Keep ports 5080 and 5173 free and stop manually running development servers before browser tests. Run the two suites sequentially through the npm commands: the built .NET browser runner owns the isolated database and API lifecycle, and seeds only the demo suite. Playwright uses one worker, no automatic retries, and separate failure-trace directories.

Coverage includes domain rules, application use cases, real PostgreSQL constraints and concurrent transactions, API contracts and safeguards, React interactions, and complete browser workflows. See [local test support](tests/InventoryLite.TestSupport/README.md).

Runtime-role security tests are a separate opt-in requiring `INVENTORY_ROLE_TEST_POSTGRES`, additional administrator capabilities, and loopback trust authentication on a dedicated disposable PostgreSQL instance. They are skipped by default, including in CI. See [runtime-role test requirements](scripts/runtime-role/README.md); do not enable trust authentication on a shared or deployed server.

## Continuous integration

[CI](.github/workflows/ci.yml) runs on pull requests and pushes to `main`. It builds the backend in Debug, runs backend unit and database integration tests against a disposable PostgreSQL 18 service, checks frontend types and lint, runs frontend tests, builds the frontend, and runs both Playwright suites. The seeded suite also runs after a regression-suite failure. Failure traces are retained for seven days.

The workflow uses pinned actions, read-only repository permissions, and a public fixture-only database credential. It requires no repository secrets, cloud account, live service, or private repository. Runtime-role tests remain explicitly opt-in as described above. Deployment is not part of this workflow.

## License

[MIT](LICENSE). Bundled dependency license notices are preserved in [THIRD_PARTY_NOTICES.txt](frontend/public/THIRD_PARTY_NOTICES.txt).

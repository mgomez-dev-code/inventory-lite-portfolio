# Local PostgreSQL test support

LocalPostgresDatabase provides isolated PostgreSQL databases for Infrastructure, API, and browser tests. Use an existing PostgreSQL 18 server on localhost, 127.0.0.1, or ::1. No cloud database is required.

Set INVENTORY_TEST_POSTGRES privately in the test process environment to an Npgsql connection string targeting the postgres maintenance database. Use a dedicated local test role with CREATEDB permission. Do not use application or cloud credentials, put connection strings in command-line arguments, or commit them.

From the repository root:

```powershell
dotnet restore InventoryLite.sln
dotnet build InventoryLite.sln --configuration Debug --no-restore
dotnet test InventoryLite.sln --configuration Debug --no-build --no-restore
```

Without the local fixture variable, database-backed cases are skipped; configured but invalid or unreachable connections fail. Tests validate that the connection targets loopback and create randomly named inventory_test databases. They migrate and dispose only their owned test databases. Dispose all connections before cleanup. Abrupt termination may leave test databases; inspect before manual cleanup.

Browser suites require frontend dependencies and Playwright Chromium. Build the backend in Debug first, keep ports 5080 and 5173 free, then run from frontend:

```powershell
npm.cmd ci
npx.cmd playwright install chromium
npm.cmd run test:e2e
npm.cmd run test:demo
```

Use npm/npx on shells without the Windows .cmd requirement. Run suites sequentially. The browser runner creates a separate database for each suite, explicitly initializes the API database, and seeds only the demo suite. It owns API process shutdown and database cleanup. Credentials are passed to child API processes through environment variables and removed from the Playwright environment.

The Playwright global setup requires this runner. Direct Playwright execution does not own the database lifecycle and is rejected. The npm scripts invoke the built Debug runner assembly. Separate output directories preserve regression and demo failure traces.

Runtime-role security tests are a separate opt-in and need additional permissions and a dedicated disposable instance. See ../../scripts/runtime-role/README.md.

Application runtime configuration uses ConnectionStrings__Inventory. Startup does not migrate or seed automatically. Apply migrations with the explicit --initialize-database command and optionally seed a fresh local Development database with --seed-demo. Never initialize or seed an existing deployed database during local validation.

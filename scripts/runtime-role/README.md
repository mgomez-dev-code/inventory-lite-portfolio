# Local PostgreSQL runtime permission tests

The audit.sql, provision.sql, and verify.sql scripts implement the PostgreSQL 18 runtime permission contract and are required by RuntimeRoleTests.cs. Keep their filenames and directory unchanged.

Use these tests only against a disposable loopback PostgreSQL 18 instance. Set INVENTORY_ROLE_TEST_POSTGRES privately in the test process environment to an administrator connection targeting the postgres maintenance database. The administrator needs CREATEDB, CREATEROLE, and permission to SET ROLE. The runtime-role tests also expect loopback trust authentication for their temporary role; configure that only on a dedicated disposable instance, never a shared or deployed server.

Run from the repository root:

```powershell
dotnet test tests/InventoryLite.Infrastructure.Tests/InventoryLite.Infrastructure.Tests.csproj --filter FullyQualifiedName~RuntimeRoleTests
```

Without INVENTORY_ROLE_TEST_POSTGRES these opt-in cases are skipped. The tests create a randomly named database and role, apply migrations, inspect grants, and verify allowed repository operations and denied administrative operations. Cleanup removes the owned test database and generated role; abrupt termination may leave test resources requiring inspection.

The SQL scripts do not establish connections themselves. audit.sql inspects permissions; provision.sql changes grants and creates a restricted role after an explicit session acknowledgement; verify.sql checks the permission contract. Do not execute them against existing infrastructure as part of local setup. The test harness supplies its generated role name and acknowledgement.

Never commit connection strings, passwords, or administrator credentials. These tests require no cloud account or deployment configuration.

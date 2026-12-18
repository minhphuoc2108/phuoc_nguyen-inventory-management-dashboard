# Backend Quickstart and Validation

This guide runs the backend only. API shapes are described in [openapi.yaml](openapi.yaml); entity relationships and rules are in [backend-data-model.md](backend-data-model.md).

## Prerequisites

- .NET 10 SDK.
- Windows PowerShell for the included setup and load scripts.
- SQLite is used by the API; no separate database server is required for local evaluation.

## Build and test

Run from the repository root:

```powershell
dotnet restore .\backend\InventoryDashboard.sln
dotnet build .\backend\InventoryDashboard.sln --no-restore
dotnet test .\backend\InventoryDashboard.sln --no-build
```

The unit and integration suites validate domain rules, dealership authorization, persistence and migrations, API operations, health endpoints, catalog behavior, import, and seeding. The separate 5,000-record test has a two-second threshold; it is not the 100k/100-client target.

## Configure a local Development identity

The API does not commit a usable API key. Configure an identity-to-dealership mapping in the API process environment. The identity and API key must be set together with at least one dealership ID:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Authentication__Development__Identities__0__ManagerId = 'local-manager'
$env:Authentication__Development__Identities__0__ApiKey = 'replace-with-a-local-random-key'
$env:Authentication__Development__Identities__0__DealershipIds__0 = 'dceea010-31e8-40b8-b10b-533119c63bd0'
$env:Inventory__DatabasePath = 'inventory-dashboard.dev.db'
```

The API expects protected requests to include `X-Manager-Id` and `X-API-Key`. This simple mapping is Development-only and is not suitable for public deployment.

## Run the API

In the configured PowerShell window:

```powershell
dotnet run --project .\backend\src\InventoryDashboard.Api\InventoryDashboard.Api.csproj
```

Use the HTTP address printed by `dotnet run`. Startup applies pending migrations and conditionally initializes deterministic sample data in an empty Development dealership. Set `$env:Inventory__SeedDemoData = 'false'` before startup to disable demo seeding. Check `/health/live` and `/health/ready`; Development-only Swagger UI is at `/swagger`, and the generated document is `/openapi/v1.json`.

## Tracing

The API creates OpenTelemetry server spans and EF Core database spans. Send the W3C `traceparent` header to continue a trace; each response returns `X-Trace-ID`, and request-completion logs include that trace ID alongside `X-Correlation-ID`.

To print spans during a local walkthrough, set this before starting the API:

```powershell
$env:OpenTelemetry__Tracing__ConsoleExporter = 'true'
```

For an OTLP-compatible collector, configure its endpoint instead:

```powershell
$env:OTEL_EXPORTER_OTLP_ENDPOINT = 'http://localhost:4317'
```

For higher traffic, reduce export volume with the standard parent-based ratio sampler, for example `OTEL_TRACES_SAMPLER=parentbased_traceidratio` and `OTEL_TRACES_SAMPLER_ARG=0.1`. The EF Core instrumentation dependency is currently prerelease; verify its stability before production adoption.

## End-to-end checks

1. **Health and authorization**
   - Request `/health/live` and `/health/ready`; expect 200 when the process and database are ready.
   - Call a protected route with the configured headers and verify the authorized dealership path succeeds.
   - Call the same route for an unauthorized dealership; expect access denial without vehicle data.
2. **Inventory and catalogs**
   - Create a vehicle under `/api/v1/dealerships/{dealershipId}/vehicles`.
   - Call `/api/v1/catalog/makes` and `/api/v1/catalog/makes/{makeId}/models`.
   - Search/list with status, Make, Model, age, and inclusive arrival-date filters. Verify combined filters use AND semantics and invalid or reversed ranges fail validation.
   - Continue with `nextCursor`; verify stable ordering and no repeated records. `page` remains a legacy offset option; use the cursor for sequential traversal.
3. **Aging and summary**
   - Verify the 90/91 whole dealership-local day boundary and unknown missing/future dates.
   - Compare aging results and summary totals across all active inventory; the summary is not derived from the current list page.
4. **Action history**
   - Append an action only for active aging stock and send an `Idempotency-Key`.
   - Retry with the same key; verify the original result is returned without another history row.
   - Verify new writes are rejected after the vehicle ceases to qualify and the earlier history remains readable.
5. **CSV import and seeding**
   - The documented CSV schema is `VIN,StockNumber,Make,Model,VehicleType,ModelYear,ArrivalDate,AskingPrice`; the checked-in sample is [samples/vehicles-100.csv](../samples/vehicles-100.csv).
   - `scripts/Initialize-Inventory.ps1` imports this 100-row fixture only into an empty authorized dealership. It requires `INVENTORY_MANAGER_ID`, `INVENTORY_API_KEY`, and `INVENTORY_DEALERSHIP_ID` in the client shell.
   - For CSV testing, start with a fresh database and set `$env:Inventory__SeedDemoData = 'false'`; run the initializer and expect 100 imported vehicles. A rejected batch must not partially persist vehicles or catalog entries.
6. **Load test**
   - Use a new Development database, set the app's `Inventory__DatabasePath` to its absolute path, and disable demo seeding. Start the API and set `INVENTORY_MANAGER_ID`, `INVENTORY_API_KEY`, and `INVENTORY_DEALERSHIP_ID` in the client PowerShell process.
   - Run at the repository root:

     ```powershell
     powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Invoke-InventoryLoadTest.ps1 `
       -DatasetSize 100000 -Concurrency 100 -RequestCount 1000 `
       -DatabasePath 'C:\path\to\inventory-load.db'
     ```

   - The script builds the dataset in batches of at most 1,000 through the production import endpoint, then performs an exact 90/10 read/create request mix. It records read/write and aggregate p50/p95/p99 latency, throughput, failures, API process CPU/memory when discoverable, environment, and database/WAL file sizes when supplied. A 200 ms read-p95 pass is valid only with at least 100,000 records, 100 concurrent requests, 1,000 total requests, and no failed workload calls.
   - The script writes `inventory-load-report-*.json` in the current directory. Preserve the report with the API/database configuration, page/filter details, cache state, and logs. HTTP write failures such as SQLite lock errors count as failures; the failure response/log is the evidence to examine. Database-file samples do not measure storage I/O or prove multi-instance safety.
   - **Recorded local run (2026-10-12): target failed.** On Windows 10.0.26200 with 12 logical processors, .NET 10, and SQLite, the harness loaded 100,000 vehicles, then ran 1,000 requests at concurrency 100 (900 list reads with page size 50 and 100 creates). It recorded zero failed requests and zero SQLite busy/locked failures, 34.27 requests/second, and list-read p50/p95/p99 of 2,731/4,695/4,985 ms. The read p95 target is below 200 ms, so this run did not meet it. The API process peaked at approximately 283 MB working set; the database measured approximately 61.7 MB and the WAL approximately 8.9 MB. The database-size samples were unchanged across the request phase.
   - This was a single local run, immediately after data import, without controlled cache clearing or storage-I/O measurement; it is not production capacity evidence. The generated [benchmark JSON report](../inventory-load-report-20261012-231244.json) contains the machine and workload fields. Rerun on the intended deployment environment before making a capacity claim.

## Focused test commands

```powershell
dotnet test .\backend\tests\InventoryDashboard.UnitTests\InventoryDashboard.UnitTests.csproj
dotnet test .\backend\tests\InventoryDashboard.IntegrationTests\InventoryDashboard.IntegrationTests.csproj
```

See [README.md](../README.md) for the architecture summary and [system-design.md](./system-design.md) for bounded-context, Clean Architecture without CQRS, SQLite, and scale-out decisions.

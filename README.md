# Intelligent Inventory API

A backend-only dealership inventory service built with .NET 10, ASP.NET Core, EF Core, and SQLite. It exposes dealership-scoped inventory, Make/Model catalogs, aging-stock summaries, append-only action history, and atomic CSV import. No frontend or cloud account is required.

## Run locally (Windows PowerShell)

Prerequisite: .NET 10 SDK. From the repository root:

```powershell
dotnet restore .\backend\InventoryDashboard.sln
dotnet test .\backend\InventoryDashboard.sln
```

The Development authentication scheme is intentionally fail-closed: no usable manager key is committed. Configure a local identity and its dealership access before starting the API. Do not use this Development-only API-key scheme in production.

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Authentication__Development__Identities__0__ManagerId = 'local-manager'
$env:Authentication__Development__Identities__0__ApiKey = 'replace-with-a-local-random-key'
$env:Authentication__Development__Identities__0__DealershipIds__0 = 'dceea010-31e8-40b8-b10b-533119c63bd0'
$env:Inventory__DatabasePath = 'inventory-dashboard.dev.db'
dotnet run --project .\backend\src\InventoryDashboard.Api\InventoryDashboard.Api.csproj
```

The API applies pending EF Core migrations at startup. In Development, deterministic fictional sample data is seeded only when enabled and the configured dealership has no inventory; `Inventory__SeedDemoData` defaults to `true`. The sample dealership ID above is the configured local demo dealership. Readiness is at `/health/ready`, liveness at `/health/live`, metrics at `/metrics`, and the Development-only Swagger UI and generated OpenAPI document are at `/swagger` and `/openapi/v1.json`.

In a second PowerShell window, configure matching client credentials and call the CSV initializer:

```powershell
$env:INVENTORY_MANAGER_ID = 'local-manager'
$env:INVENTORY_API_KEY = 'replace-with-a-local-random-key'
$env:INVENTORY_DEALERSHIP_ID = 'dceea010-31e8-40b8-b10b-533119c63bd0'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Initialize-Inventory.ps1
```

The initializer imports [the 100-vehicle CSV](./samples/vehicles-100.csv) only when the authorized dealership is empty. To exercise import instead of automatic seeding, stop the API, use a fresh database path, set `$env:Inventory__SeedDemoData = 'false'` before starting it, then run the initializer. The execution-policy override applies only to that PowerShell process.

## API overview

- `GET/POST /api/v1/dealerships/{dealershipId}/vehicles`: bounded, filterable inventory reads and vehicle creation.
- `GET/PUT/DELETE /api/v1/dealerships/{dealershipId}/vehicles/{vehicleId}`: scoped detail, update, and soft deactivation.
- `GET /api/v1/catalog/makes` and `GET /api/v1/catalog/makes/{makeId}/models`: normalized catalog options.
- `GET /api/v1/dealerships/{dealershipId}/inventory/aging`, `/inventory/summary`, and `/inventory/action-priorities`: aging records, whole-inventory KPIs, and the bounded oldest-first follow-up list.
- `GET/POST /api/v1/dealerships/{dealershipId}/vehicles/{vehicleId}/actions`: chronological, append-only history; new actions require active aging stock.
- `POST /api/v1/dealerships/{dealershipId}/vehicles/import`: atomic UTF-8 CSV import (maximum 5 MiB and 1,000 data rows).

Protected requests send `X-Manager-Id` and `X-API-Key`; the configured identity resolves the dealership IDs it may access. The Development scheme is rejected outside the Development environment. See the [OpenAPI contract](./docs/openapi.yaml) for filters, limits, and errors.

## Observability, tracing, and logs

Every response includes `X-Correlation-ID` and `X-Trace-ID`. Clients may send a single correlation ID containing up to 128 letters, digits, hyphens, underscores, or periods; if it is missing or invalid, the API generates one. Distributed trace context follows W3C Trace Context: send `traceparent` to continue a trace, or the API creates a new trace. Problem Details includes both `correlationId` and `traceId`.

OpenTelemetry creates server spans for ASP.NET Core requests and database spans for EF Core relational commands. The request logs include both correlation and trace IDs, allowing a request to be found in logs and its distributed trace. No trace exporter is required to run the application.

For a local walkthrough, set `$env:OpenTelemetry__Tracing__ConsoleExporter = 'true'` before starting the API; spans are written to the console. To send traces to an OTLP-compatible collector, set `$env:OTEL_EXPORTER_OTLP_ENDPOINT = 'http://localhost:4317'`. The API assigns the `inventory-dashboard-api` service name. The default sampler records all traces for local assessment; for higher-traffic deployments, configure `OTEL_TRACES_SAMPLER=parentbased_traceidratio` and `OTEL_TRACES_SAMPLER_ARG=0.1`, then tune the ratio against the operational needs.

Successful action writes and CSV imports log their outcome without recording action text, notes, credentials, or request bodies. The EF Core instrumentation package is currently prerelease; review its maturity and replace or pin a stable alternative before production use.

## AI Collaboration Narrative

I used generative AI as a development assistant while retaining ownership of the requirements, design choices, and final code.

### Strategy

- Used a spec-driven workflow to clarify the dealership inventory scenario, write down acceptance criteria, compare architecture options, identify edge cases, plan tasks, and implement in small, testable changes.
- Asked AI to explain trade-offs among a modular monolith, microservices, DDD, CQRS, and event-driven processing rather than accepting a pattern by default.
- Kept suggestions aligned to the selected backend scope and existing REST contract.

### Verification and refinement

- Reviewed generated proposals against repository code, business rules, OpenAPI, and dependency boundaries before applying them.
- Refined behavior using concrete edge cases such as dealership-local day 90/day 91, cross-dealership authorization, idempotent retries, and all-or-nothing imports.
- Used compiler output, focused tests, the full backend test suite, API integration tests, and measured load-test results to identify and correct problems.
- Did not treat AI-generated performance statements as evidence; reported the measured inventory-read p95 and its unmet target.

### Quality ownership

I am responsible for reviewing the final changes, keeping credentials and user-provided notes out of logs, confirming tests/builds on the submitted revision, and documenting limitations honestly. AI accelerated exploration and iteration but did not replace code review, test evidence, or engineering judgment.

## Architecture highlights

The API is a single-deployable modular monolith organized around an Inventory bounded context and four projects: Domain, Application, Infrastructure, and API. Application services coordinate vehicle lifecycle, action eligibility/idempotency, and CSV import; Infrastructure supplies EF Core/SQLite persistence and bounded query projections. DDD is applied to concrete business invariants (VIN/catalog identity, dealership-local aging, action eligibility, and import atomicity). Action history is an audit log, not event sourcing; background messaging and separate deployment units are not currently required.

The consolidated backend-only architecture, REST conventions, project boundaries, and measured workload evidence are summarized in [backend-architecture.md](./docs/backend-architecture.md).

This design demonstrates .NET architecture without claiming that SQLite is a high-concurrency production store. SQLite serializes writes. A local 100,000-vehicle/100-client run completed without request or SQLite lock failures but missed the list-read p95 target (4,695 ms versus less than 200 ms); its conditions and report are recorded in the [backend quickstart](./docs/backend-quickstart.md). This is not production capacity evidence. The [system design](./docs/system-design.md) describes constraints and a measured scale-out path. A repeatable harness is available at [Invoke-InventoryLoadTest.ps1](./scripts/Invoke-InventoryLoadTest.ps1); rerun it on the intended deployment machine before making a capacity claim.

## Tests and assessment walkthrough

```powershell
dotnet test .\backend\InventoryDashboard.sln
dotnet test .\backend\tests\InventoryDashboard.ApplicationTests\InventoryDashboard.ApplicationTests.csproj
dotnet test .\backend\tests\InventoryDashboard.ArchitectureTests\InventoryDashboard.ArchitectureTests.csproj
```

For an interview walkthrough, explain the bounded context and why this is a modular monolith; demonstrate dealership authorization and isolation, catalog-backed writes, cursor pagination, the 90/91-day boundary, idempotent action history, and atomic import; then distinguish verified test results from the separate load target.

See the [backend quickstart](./docs/backend-quickstart.md) for end-to-end checks and load-harness usage.

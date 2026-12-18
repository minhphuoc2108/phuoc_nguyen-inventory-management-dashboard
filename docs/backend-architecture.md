# Inventory Backend: Architecture, API, and Verification

**Status:** Current implementation  
**Runtime:** .NET 10, ASP.NET Core, EF Core, SQLite  
**Scope:** Backend only. This document is the consolidated backend architecture entry point. Detailed source feature specifications remain in their original folders as requested.

## Product and API Scope

The backend supports dealership-scoped vehicle inventory, Make/Model catalogs, date and age filters, aging-stock summaries, append-only action history with idempotent creation, atomic CSV import, Development sample data, authentication/authorization, health checks, and process-local metrics. The inventory summary exposes four non-overlapping known-age bands (0–30, 31–60, 61–89, and 90+ days), each with count and asking-price total; unknown ages are reported separately. The 90+ display band starts at day 90, while action eligibility still requires stock older than 90 days.

The API is a single deployable service. Existing public paths and payloads are documented in the [OpenAPI contract](./openapi.yaml). Important resource routes include:

| Resource | Operations |
|---|---|
| Dealership vehicles | `GET` and `POST /api/v1/dealerships/{dealershipId}/vehicles`; `GET`, `PUT`, and `DELETE /api/v1/dealerships/{dealershipId}/vehicles/{id}` |
| Catalog | `GET /api/v1/catalog/makes`; `GET /api/v1/catalog/makes/{makeId}/models` |
| Inventory views | `GET /api/v1/dealerships/{dealershipId}/inventory/aging`; `GET /api/v1/dealerships/{dealershipId}/inventory/summary` |
| Dashboard priorities | `GET /api/v1/dealerships/{dealershipId}/inventory/action-priorities?limit=5` |
| Action history | `GET` and `POST /api/v1/dealerships/{dealershipId}/vehicles/{vehicleId}/actions` |
| CSV import | `POST /api/v1/dealerships/{dealershipId}/vehicles/import` |
| Operations | `GET /health/live`, `GET /health/ready`, `GET /metrics` |

Compatibility aliases without a dealership in the route remain available for existing clients. New clients should use dealership-scoped routes. Protected calls require an authorized manager identity and dealership scope.

REST behavior follows resource-oriented HTTP semantics: creation returns `201 Created` with a resource location, reads and updates return `200 OK`, and deactivation returns `204 No Content`. Invalid input and expected application failures use `application/problem+json`. Collection queries validate filter and sort values, enforce a maximum page size, and support deterministic cursor traversal. Action creation accepts an idempotency key.

## Architecture and Dependency Direction

The backend uses a four-project modular monolith:

```text
InventoryDashboard.Domain          -> no application or infrastructure project
InventoryDashboard.Application     -> Domain
InventoryDashboard.Infrastructure  -> Application, Domain
InventoryDashboard.Api             -> Application, Infrastructure
```

- **Domain** contains Inventory business concepts and behavior. `Vehicle` protects lifecycle and action-history rules; Make/Model identity and dealership-local aging have explicit domain behavior.
- **Application** contains cohesive business-capability services, input/output contracts, cross-field validation, errors, and focused ports. A service can coordinate both reads and writes for its capability.
- **Infrastructure** implements the ports using EF Core/SQLite, database projections, migrations, CSV parsing, seeding, and readiness checks.
- **API** handles HTTP binding, authorization, Problem Details, OpenAPI, middleware, and composition. Controllers call Application services and do not access EF Core directly.

Business responsibilities stay close to the rules they protect. A vehicle is aging only after more than 90 dealership-local calendar days; missing and future arrival dates are unknown. VIN identity is unique within a dealership, Make/Model names are normalized, actions require active aging stock, action history is append-only, and CSV imports commit all vehicles/catalog changes or none.

The action-priorities query returns the oldest active aging vehicles with no action history, capped at five records by default. It also reports the full eligible count so a dashboard can show both a short worklist and the size of the backlog. Infrastructure filters and orders in SQL using dealership-local age and a stable vehicle-ID tie-breaker; it does not load the dealership's full inventory into memory. The query requires authorization for the route dealership.

### Applied Design Principles and Patterns

- **SOLID:** cohesive responsibilities; Application-owned abstractions; small persistence ports; adapters and test doubles honor the same contracts; dependencies point inward.
- **Aggregate root:** `Vehicle` owns relevant lifecycle and action eligibility behavior without requiring a dealership-wide object graph.
- **Application service:** inventory, actions, dashboard, and import workflows are grouped by business capability.
- **Ports and adapters:** Application defines focused external-operation contracts; Infrastructure supplies EF Core and CSV adapters.
- **Dependency injection:** the API composition root registers Application services and Infrastructure implementations.
- **Central exception handling:** expected application failures are translated consistently to Problem Details at the HTTP boundary, including the request path and correlation ID; unexpected failures receive a generic error response and correlation context.

Patterns are limited to responsibilities that already exist. There is no mediator stack, separate read database, event bus, event sourcing, generic repository, or speculative plugin framework.

## Request and Persistence Flow

```text
HTTP request
  -> API authentication, authorization, and HTTP binding
  -> Application cross-field validation
  -> Application service for the business capability
  -> Domain behavior and Application-owned ports
  -> Infrastructure adapter
  -> EF Core / SQLite
  -> Application result or failure
  -> REST response / Problem Details
```

Inventory search and summary projections remain database-efficient Infrastructure operations behind Application contracts. This keeps filtering and aggregation in SQL without exposing `IQueryable` or EF Core to the inner layers. CSV writes use one explicit transaction for the complete batch. Database constraints complement application checks for concurrent VIN, catalog, and idempotency conflicts.

## Data, Security, and Operations

SQLite is the local assessment database and persists to the configured `Inventory:DatabasePath`. Preserve the existing migration IDs, mappings, and data. SQLite serializes writers and a WAL database file is not a shared multi-instance store. If measured requirements exceed its concurrency or availability limits, evaluate PostgreSQL or SQL Server and rerun the documented workload before considering multiple API instances.

The manager/API-key mapping is Development-only and fails closed when credentials or mappings are absent. It is not production authentication. A production deployment needs an established identity provider, secure secret management, TLS, suitable rate limits, database monitoring, backup/restore procedures, and operational alerts.

`/health/live` reports process liveness. `/health/ready` checks database readiness. `/metrics` exposes process-local aggregate HTTP counts/duration and SQLite busy-failure totals; it is not distributed telemetry. OpenTelemetry emits ASP.NET Core server spans and EF Core relational database spans, with W3C `traceparent` propagation. The API returns `X-Trace-ID` and records it alongside `X-Correlation-ID` in structured request logs and Problem Details. Console and OTLP exporters are opt-in. The EF Core instrumentation dependency is prerelease and should be reevaluated before production. Logs and traces must not contain credentials, CSV contents, complete request bodies, or free-form notes.

Every request returns a validated `X-Correlation-ID`: a valid caller value is preserved, otherwise the API generates one. Structured request-completion and unexpected-failure logs include the ID and HTTP method, path, status, and duration. Successful action writes and CSV imports also log operation identifiers and outcome counts, without logging user-provided action text or notes.

CSV import accepts UTF-8 data with the documented headers, up to 5 MiB and 1,000 data rows. The [100-vehicle sample](../samples/vehicles-100.csv) and [initializer](../scripts/Initialize-Inventory.ps1) support local evaluation.

## Build, Test, and Run

From the repository root in Windows PowerShell:

```powershell
dotnet restore .\backend\InventoryDashboard.sln
dotnet build .\backend\InventoryDashboard.sln --no-restore
dotnet test .\backend\InventoryDashboard.sln
dotnet test .\backend\tests\InventoryDashboard.ArchitectureTests\InventoryDashboard.ArchitectureTests.csproj
dotnet run --project .\backend\src\InventoryDashboard.Api\InventoryDashboard.Api.csproj
```

Configure a Development identity through environment variables before running the API:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Authentication__Development__Identities__0__ManagerId = 'local-manager'
$env:Authentication__Development__Identities__0__ApiKey = 'replace-with-a-local-random-key'
$env:Authentication__Development__Identities__0__DealershipIds__0 = 'dceea010-31e8-40b8-b10b-533119c63bd0'
$env:Inventory__DatabasePath = 'inventory-dashboard.dev.db'
```

The API applies pending migrations at startup. Development sample seeding can be disabled with `$env:Inventory__SeedDemoData = 'false'`. See the detailed [backend quickstart](./backend-quickstart.md) for local verification and the [architecture-refactor quickstart](./architecture-refactor-quickstart.md) for isolated database-copy verification and the benchmark procedure.

## Performance Evidence and Limits

The recorded local mixed-workload run used 100,000 vehicles, 100 concurrent clients, and 1,000 requests with a 90% page-size-50 read / 10% create mix. The read p95 was 4,695 ms against the target of less than 200 ms; the target failed. There were zero failed requests and zero SQLite busy/locked failures. A later same-machine comparison recorded 3,851 ms read p95, also above target. These are uncontrolled local observations, not production capacity claims. See the [architecture-refactor quickstart](./architecture-refactor-quickstart.md) and its recorded results.

## Supporting Submission Documents

- [OpenAPI contract](./openapi.yaml)
- [Backend data model](./backend-data-model.md)
- [Backend quickstart](./backend-quickstart.md)
- [Architecture-refactor verification](./architecture-refactor-quickstart.md)

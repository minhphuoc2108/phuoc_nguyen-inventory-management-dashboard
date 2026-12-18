# System Design: Intelligent Inventory API

## Purpose and Scope

The system is a backend inventory API for dealership managers and authorized clients. This document describes the intended Clean Architecture and pragmatic DDD structure for the backend refactor. The refactor changes code ownership and dependency direction, not the API's business scope, database schema, or client-visible contract.

The service provides dealership-scoped vehicle and catalog operations, aging-stock summaries, a bounded oldest-aging action-priority list, append-only manager actions, CSV import, development seeding, authentication/authorization, health, and telemetry. The Angular client is outside the backend architecture refactor and consumes the dealership-scoped REST APIs.

## Why This Refactor Serves the Inventory Feature

This feature's important behavior is business-specific: a vehicle is aging only after more than 90 dealership-local calendar days; a manager action is valid only for eligible stock; VIN and catalog identities must remain unique; imports must be atomic; and every dealership operation must respect authorization boundaries. In a single API project, these rules are easy to scatter across controllers, EF handlers, import code, and reports.

The refactor gives those rules an explicit home and makes dependency direction enforceable:

- Managers benefit because an internal code change is less likely to alter inventory, aging, action-history, import, or authorization behavior.
- Developers can test business rules without launching ASP.NET Core or SQLite, making boundary cases faster to verify.
- Application use cases can be tested with small substitutes for persistence and time while SQLite integration tests continue to verify real transactions and constraints.
- Infrastructure changes, such as adapting database configuration, do not require domain rules to reference EF Core.
- The API remains a single deployable service; the action-priorities route is a bounded addition to the dashboard read surface, not a new service or persistence model.

This approach is deliberately pragmatic: it adds boundaries only where they protect real business rules and tests. It does not add a service bus, event sourcing, a generic repository, or extra deployment units.

## Technology Choices

| Technology                                 | Role and justification                                                                                                                                          |
| ------------------------------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| C# / .NET 10                               | Supported platform for the backend; provides a mature runtime, ASP.NET Core hosting, dependency injection, configuration, and structured logging.               |
| ASP.NET Core Web API                       | Exposes dealership-scoped REST endpoints, authentication/authorization, health checks, and centralized Problem Details responses.                               |
| Entity Framework Core 10                   | Implements relational persistence and migrations while keeping persistence concerns in Infrastructure.                                                          |
| SQLite                                     | Keeps local setup self-contained and persistent for assessment. It is not treated as a shared multi-instance production database because writes are serialized. |
| OpenAPI and Swagger UI                     | Documents the REST contract and provides an interactive local client for manual verification without requiring the dashboard.                                   |
| OpenTelemetry                              | Produces W3C-compatible ASP.NET Core request and EF Core database traces, with optional console or OTLP export and trace/log correlation.                         |
| xUnit and ASP.NET Core integration testing | Tests domain/application behavior independently and verifies HTTP, persistence, authorization, and transaction behavior against SQLite.                         |

## Target .NET Architecture

```mermaid
flowchart BT
    Domain[InventoryDashboard.Domain]
    Application[InventoryDashboard.Application]
    Infrastructure[InventoryDashboard.Infrastructure]
    Api[InventoryDashboard.Api / HTTP Presentation]
    Client[Manager / API client]
    Database[(SQLite)]

    Application --> Domain
    Infrastructure --> Application
    Infrastructure --> Domain
    Api --> Application
    Api --> Infrastructure
    Client -->|Existing REST contract| Api
    Infrastructure --> Database
```

The four production projects run as one modular monolith and one API process:

- **Domain**: Inventory entities, value objects, domain policies, and invariant-preserving behavior. It has no dependency on ASP.NET Core, EF Core, SQLite, CsvHelper, or API DTOs.
- **Application**: Cohesive business use cases, input/output models, errors, and focused ports for persistence, time, and import needs. Services expose workflow methods and may coordinate reads and writes together.
- **Infrastructure**: EF Core context, mappings, SQLite setup, migrations, seed data, port adapters, CSV parser adapter, and database readiness implementation.
- **API/Presentation**: Existing HTTP controllers, authentication, authorization, API request/response mapping, Problem Details, health/metrics endpoints, OpenAPI, middleware, tracing, and dependency-injection composition.

### Implemented Responsibilities

The refactor is implemented rather than a future-state proposal. `InventoryService` owns vehicle validation, dealership-local date evaluation, VIN checks, and domain lifecycle changes. `ActionService` owns request validation, idempotency lookup, aging eligibility, and domain action recording. `VehicleImportService` owns CSV-import validation/orchestration and submits the complete resolved batch to the atomic persistence port. These use cases are exercised through fake Application ports.

Infrastructure retains EF-specific bounded projections for inventory search, catalog options, dashboard summaries, and dashboard action priorities, where translating filters/aggregates to SQL avoids materializing a dealership's inventory in memory. The action-priority query selects only active vehicles older than 90 dealership-local calendar days with no action history, orders by oldest arrival date and stable vehicle ID, returns at most five records, and reports the full eligible count. It also owns unique-constraint recovery for concurrent idempotency retries and the explicit SQLite import transaction. These projections are efficient persistence implementations behind the same Application service contracts.

### Dependency Rules

```text
Domain          -> no project references
Application     -> Domain
Infrastructure  -> Application, Domain
Api             -> Application, Infrastructure
```

Project references enforce inward dependencies at build time. Architecture tests add regression checks. Controllers must not inject `InventoryDbContext`; Application must not reference ASP.NET Core or EF Core.

## DDD Model and Invariants

- **Bounded context**: Inventory. Dashboard summary and CSV onboarding are inventory application use cases, not separate domains or services.
- **Vehicle aggregate root**: Owns behavior for per-vehicle lifecycle and action eligibility/history changes. Actions remain append-only. Load only the aggregate data needed for a change; do not load a dealership's entire inventory to mutate one vehicle.
- **Dealership**: Supplies authorization scope, time zone, and currency context. It does not own an unbounded in-memory list of all vehicles.
- **Make/Model**: Normalized catalog concepts; each Model belongs to one Make. Catalog resolution is transactional with vehicle writes/imports. Database uniqueness protects against concurrent requests.
- **Cross-record invariants**: VIN uniqueness and action idempotency require application checks and database unique indexes; a single aggregate cannot guarantee global uniqueness.
- **Aging**: Arrival dates are calendar dates. Compute stock age against the dealership-local current date; exactly 90 days is not aging and day 91 is aging. Missing/future dates remain unknown. The summary's four known-age bands are 0–30, 31–60, 61–89, and 90+ days; the 90+ band includes day 90, while unknown ages remain in a separate count. Each band includes its vehicle count and asking-price total in minor units.
- **Actions**: An action is accepted only for active aging stock. A retry with the same idempotency key for that vehicle returns the original result. Existing history remains readable after a vehicle becomes inactive or crosses the age threshold.
- **Import**: Validate the full UTF-8 CSV before writing and commit vehicles plus newly resolved catalogs atomically. Initial limits remain 5 MiB and 1,000 rows.
- **Persistence**: SQLite remains the local assessment database. Prices are integer minor units. Existing schema and migration history must be preserved during the code move.

EF Core entities and mapping details belong in Infrastructure. Domain entities should express meaningful behavior rather than merely mirror database rows. Make/Model may remain reference entities outside the Vehicle aggregate where that avoids unnecessary aggregate loading.

## Application Flow

Application services group work by business capability and may expose reads and writes through the same service boundary. Both use the same database:

1. ASP.NET Core authenticates the caller and resolves the authorized dealership scope.
2. ASP.NET Core binds the HTTP request; Application validation checks cross-field query rules and reports failures as application errors.
3. A cohesive service such as `InventoryService`, `ActionService`, or `VehicleImportService` coordinates writes and domain rules through focused application-owned ports. Read-only filter/aggregate use cases request bounded projections through the same Application boundary.
4. For reads, the same application service obtains a bounded projection through a port; Infrastructure may implement it with an efficient EF query.
5. The controller returns the result; shared API exception handling maps framework-independent errors to Problem Details with the request path and correlation ID.

Search criteria and projection results are ordinary application contracts. Infrastructure may optimize database reads while preserving the same Application boundary.

## Generative AI in the Design Phase

Generative AI was used as a design assistant, not as the decision-maker. It helped explore the Inventory scenario, identify rules that needed explicit treatment (dealership authorization, local-date aging, action eligibility/idempotency, and atomic CSV import), and compare modular-monolith, microservices, DDD, CQRS, and event-driven options.

The design was refined through a spec-driven sequence: clarify and record requirements, analyze consistency and edge cases, choose the architecture and document trade-offs, derive implementation tasks, then review the resulting code and tests against the agreed contract. In particular, suggestions to add microservices, a broker, or a separate read model were rejected because the current scope has one bounded context, one API/database, and no independent event consumer or separately scaled read workload.

## Design Patterns and REST Conventions

The implementation uses only patterns that support the current responsibilities:

- **Layered architecture** keeps Domain, Application, Infrastructure, and HTTP presentation dependencies pointed inward.
- **Aggregate root** places vehicle lifecycle and action-history invariants on `Vehicle`.
- **Application service** coordinates workflows by capability, such as inventory, actions, dashboard summaries, and imports.
- **Ports and adapters** keep persistence and CSV I/O behind Application-owned interfaces; EF Core implementations adapt those interfaces in Infrastructure.
- **Dependency injection** composes services and adapters at the API entry point, while tests substitute focused ports.

Controllers follow resource-oriented HTTP behavior: collection creation returns `201 Created` with a resource `Location`; reads and updates return `200 OK`; deactivation returns `204 No Content`; invalid input and expected domain conflicts use `application/problem+json`. Dealership-scoped paths are authorized before access, collection queries are bounded and validated, and repeated action creation accepts an idempotency key. The legacy unscoped routes remain compatibility aliases, not a recommended pattern for new clients.

## SOLID in Practice

| Principle             | Application to this service                                                                                                                                                          |
| --------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Single Responsibility | Controllers map HTTP; application services coordinate use cases; domain objects enforce rules; infrastructure adapters perform I/O.                                                  |
| Open-Closed           | Add or refine a business policy in the domain/application boundary instead of accumulating policy branches in controllers or persistence adapters. Avoid speculative plugin systems. |
| Liskov Substitution   | Infrastructure adapters and test doubles fulfill the same focused port contracts and behavioral guarantees.                                                                          |
| Interface Segregation | Define ports around actual use-case needs rather than a kitchen-sink repository exposing every database operation.                                                                   |
| Dependency Inversion  | Domain and Application own the rules and required abstractions; Infrastructure implements those abstractions; dependencies point inward.                                             |

## Data and Request Flow

```mermaid
sequenceDiagram
    actor Manager
    participant API as ASP.NET Core API
    participant App as Application service
    participant Domain as Inventory domain
    participant Adapter as Infrastructure adapter
    participant DB as SQLite
    Manager->>API: Authorized HTTP request
    API->>App: Application input
    App->>Adapter: Load required state / projection
    Adapter->>DB: EF Core query
    DB-->>Adapter: Persisted state
    Adapter-->>App: Domain state / result
    opt Business write
        App->>Domain: Invoke invariant-preserving behavior
        Domain-->>App: Updated state or domain result
        App->>Adapter: Save atomically
        Adapter->>DB: Transactional EF Core write
        DB-->>Adapter: Commit result
        Adapter-->>App: Saved result
    end
    App-->>API: Result or application error
    API-->>Manager: Existing response/ProblemDetails
```

The Development API-key/manager mapping is a demonstration identity mechanism only. It must not be presented as production authentication.

## Storage, Migration, and Scale

SQLite keeps the assessment self-contained and durable locally, but serializes writers and is not a supported shared file for multi-instance scale-out. Keep the current schema, mappings, migration identifiers, and snapshot unchanged as the DbContext/migrations move into Infrastructure. Configure EF migrations assembly/design-time creation explicitly and verify startup against a copy of a populated database.

The local load-test baseline on 2026-10-12 used Windows 10.0.26200, 12 logical processors, .NET 10, 100,000 vehicles, 100 concurrent clients, and 1,000 requests with a 90% page-size-50 read / 10% create workload. It reported zero failed requests and zero SQLite busy/locked failures at 34.27 requests/second, but inventory-read p95 was 4,695 ms against the target of less than 200 ms. A same-machine comparison run on 2026-10-18 recorded a 3,851 ms read p95, also above target. **The measured target failed in both runs.** These local runs were not controlled for cache state or storage I/O and are not production capacity evidence. See the [baseline load-test report](../inventory-load-report-20261012-231244.json) and [architecture-refactor quickstart](./architecture-refactor-quickstart.md).

If future measured requirements exceed SQLite's write-concurrency or availability envelope, evaluate PostgreSQL or SQL Server, repeat the same workload in production-like infrastructure, and only then consider horizontal API instances, read replicas, or a separate read model. Those are not part of this refactor.

## Security and Operations

- Do not deploy the Development API-key handler as production authentication. A production deployment needs an established identity provider, policy mapping, secret management, TLS, and appropriate rate limiting.
- Every inventory, aging, summary, import, and action operation is dealership-scoped and must authorize the dealership before exposing records.
- Do not log raw credentials, whole request bodies, CSV content, or free-form action notes. Keep correlation IDs on request logs and responses.
- `/health/live` indicates process liveness; `/health/ready` checks required database readiness. Neither promises availability.
- `/metrics` exports process-local aggregate request counts and duration by method/status plus SQLite busy failures. These metrics are not distributed or aggregated across API instances.
- Every HTTP request receives a validated `X-Correlation-ID` and an OpenTelemetry `X-Trace-ID`. A valid caller correlation ID is preserved; missing or invalid values are replaced. W3C `traceparent` continues incoming trace context across services. Structured request-completion and unexpected-failure logs include correlation and trace IDs, method, path, status, and elapsed time. Problem Details includes both IDs. Successful action writes and CSV imports also emit structured operation logs without logging action text, notes, credentials, or request bodies.
- **Tracing implementation:** OpenTelemetry ASP.NET Core instrumentation creates server spans, and EF Core instrumentation creates relational database spans. The trace resource is named `inventory-dashboard-api`. Traces can be viewed locally with the opt-in console exporter or sent to an OTLP-compatible collector. The EF Core instrumentation package is currently prerelease, which is an explicit dependency-maturity limitation to resolve before production.
- **Operational strategy:** use logs to investigate an individual request, `/metrics` to observe process-local request volume/latency and SQLite busy failures, and distributed traces to inspect request-to-database latency. Readiness/liveness endpoints support health probes. Configure parent-based sampling at an appropriate ratio, centralized storage, database-specific dashboards, alert thresholds, and retention before higher-traffic deployment.
- Backups, restore drills, deployment rollback, alerting, and operational ownership remain responsibilities of the eventual deployment environment.

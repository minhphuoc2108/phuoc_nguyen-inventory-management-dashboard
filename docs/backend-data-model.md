# Data Model: Backend-Only Inventory API

This document describes domain records and their relationships without prescribing storage-specific column types. See the [system design](./system-design.md) for business rules and architecture and the [OpenAPI contract](./openapi.yaml) for public request/response shapes.

## Persisted Entities

### Dealership

Represents an inventory-owning business unit and the access boundary for its data.

| Attribute | Meaning and constraints |
|---|---|
| `id` | Stable unique identifier. |
| `name` | Required display name. |
| `timeZoneId` | Valid time zone used to determine dealership-local age. |
| `currencyCode` | Three-character currency code used for listing prices and summaries. |
| `vehicles` | Vehicles owned by this dealership. |

Caller-to-dealership access is supplied by the configured Development identity mapping for the assessment. A dealership ID in a route never grants access by itself.

### Make

Normalized vehicle manufacturer value shared by models.

| Attribute | Meaning and constraints |
|---|---|
| `id` | Stable unique identifier. |
| `name` | Trimmed display name, required, maximum 80 characters. |
| `normalizedName` | Trimmed, invariant case-folded identity key; unique. |
| `models` | Models associated with this Make. |

### Model

Normalized model name within one Make.

| Attribute | Meaning and constraints |
|---|---|
| `id` | Stable unique identifier. |
| `makeId` | Required reference to one Make. |
| `name` | Trimmed display name, required, maximum 100 characters. |
| `normalizedName` | Trimmed, invariant case-folded identity key; unique within `makeId`. |
| `vehicles` | Vehicles referencing this Model. |

Each Model belongs to one Make; a Make has many Models; many Vehicles may reference one Model. Catalog resolution and vehicle writes/imports are atomic. Failed operations leave no catalog-only rows.

### Vehicle

Represents a dealership-owned inventory unit, including its active/inactive lifecycle.

| Attribute | Meaning and constraints |
|---|---|
| `id` | Stable unique identifier. |
| `dealershipId` | Required owning dealership and authorization scope. |
| `vin` | Required 17-character VIN, excludes I/O/Q, unique within dealership across active and inactive records. |
| `stockNumber` | Optional; maximum 40 characters. |
| `modelId` | Required Model reference; Make and Model names are resolved from catalog records. |
| `vehicleType` | Required: Sedan, SUV, Truck, Van, Coupe, Wagon, or Other. |
| `modelYear` | Integer from 1886 through the next calendar year. |
| `arrivalDate` | Required on new writes; nullable for legacy records; new dates cannot be in the future locally. |
| `askingPriceMinorUnits` | Positive integer in the dealership's currency minor units. |
| `isActive` | Active/inactive inventory state; deactivation is not permanent deletion. |
| `createdAtUtc`, `updatedAtUtc` | UTC lifecycle timestamps. |
| `actionHistory` | Zero or more immutable VehicleAction records. |

Many Vehicles belong to one Dealership, reference one Model, and have zero or more actions. The Make is reached through Model.

**Derived values**:
- `ageInDays` is dealership-local whole calendar days since arrival.
- Age is unknown when arrival is missing or future-dated.
- `isAging` is true only for active vehicles with known age greater than 90 days.
- Age and aging state are calculated at read time; they are not daily-changing persisted fields.

### VehicleAction

Immutable audit entry for a decision or follow-up on a vehicle.

| Attribute | Meaning and constraints |
|---|---|
| `id` | Stable unique identifier. |
| `vehicleId` | Required vehicle reference. |
| `actionText` | Required trimmed description, 1-250 characters. |
| `status` | Required: Planned, In Progress, On Hold, or Completed. |
| `note` | Optional, maximum 1,000 characters. |
| `targetDate` | Optional calendar date. |
| `createdBy` | Resolved from the authenticated manager identity, never trusted from the body. |
| `recordedAtUtc` | Server-assigned UTC time. |
| `idempotencyKey` | Optional request key, unique per vehicle when present. A retry returns the original accepted entry. |

Changing an action or status appends a new entry; earlier entries are not overwritten. The latest entry is determined by timestamp with a stable ID tie-breaker. A new action write requires the vehicle to be active aging stock. History remains readable if it later becomes inactive or stops aging.

## Derived / Request-Scoped Records

### InventorySummary

Read-only dealership projection over all active vehicles: active count, total asking-price minor units and currency, aging count, aging vehicles without any action history, unknown-age count, four age bands for known ages (0-30, 31-60, 61-89, 90+) with counts and asking-price totals in minor units, and counts of latest action statuses. The 90+ band starts at exactly 90 days; missing and future arrival dates are represented by the separate unknown-age count and are excluded from age bands. It is not independently persisted.

### VehicleImportResult

Request result, not a persistent business entity. Success reports imported count. Failure reports row number, field, stable code, and message. A batch either commits every vehicle and its catalog references or commits none.

## Validation and Integrity

- Enforce `(dealershipId, normalizedVin)` uniqueness in persistent storage and in write validation.
- Enforce unique Make normalized keys and unique `(makeId, modelNormalizedName)` keys.
- Preserve dealership, vehicle, catalog, and history relationships when deactivating vehicles or applying migrations.
- Persist vehicle plus newly resolved Make/Model within the same atomic write. Validate the entire bounded CSV before committing the whole import.
- Enforce action status and active-aging eligibility in the write path. When supplied, an idempotency key is unique per vehicle and request retries do not append duplicate entries.
- Apply dealership authorization before revealing resource existence to another dealership.
- Queries and summaries are read-only; pages are bounded and deterministically ordered.

## Index Candidates (Verify with Query Plans)

- Unique `(DealershipId, Vin)`.
- `(DealershipId, IsActive, ArrivalDate, Id)` for active inventory and age ordering.
- `(DealershipId, ModelId, ModelYear)` for catalog/model-year filters.
- Unique `Make.NormalizedName` and unique `(Model.MakeId, Model.NormalizedName)`.
- `(VehicleId, RecordedAtUtc, Id)` for latest-action/history queries.
- Partial unique `(VehicleId, IdempotencyKey)` where a key is present.

These are candidates, not guarantees of query plans or latency. Verify against SQLite query plans and the documented load test.

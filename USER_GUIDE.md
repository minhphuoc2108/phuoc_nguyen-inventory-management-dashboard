# Intelligent Inventory Dashboard — User Guide

This guide covers local setup and the manager workflow from the first dashboard view through vehicle maintenance and action-history review.

## 1. Start the application

### Prerequisites

- Windows PowerShell.
- .NET 10 SDK.
- Node.js and npm compatible with the versions pinned in `frontend/package-lock.json`.

### Start the API

From the repository root:

```powershell
dotnet tool restore
dotnet restore .\backend\InventoryDashboard.sln
dotnet ef database update --project .\backend\src\InventoryDashboard.Api --startup-project .\backend\src\InventoryDashboard.Api
dotnet run --project .\backend\src\InventoryDashboard.Api --launch-profile http
```

The API uses `http://localhost:5096`. EF Core migrations are also applied automatically on startup. A Development startup creates the configured dealership and adds a small demo inventory only when there are no vehicles in the database. The database file is stored at `backend\src\InventoryDashboard.Api\inventory-dashboard.db` unless `Inventory:DatabasePath` is configured.

Check that the API and its database are ready:

```powershell
Invoke-RestMethod http://localhost:5096/healthz
```

### Start the Angular dashboard

In a second terminal:

```powershell
npm.cmd --prefix frontend ci
npm.cmd --prefix frontend start
```

Open `http://localhost:4200`. If your API runs at another address, update `src/app/core/api-base-url.ts` and the API's `Cors:AllowedOrigins` configuration. Keep both values aligned.

## 2. Read the overview

The top cards show:

- **Active inventory**: vehicles currently on the lot.
- **Aging stock**: active vehicles with a known age greater than 90 whole calendar days.
- **Unknown age**: active legacy records whose arrival date is missing or invalid/future.
- **Current action statuses**: status counts for each active vehicle's latest action only. Earlier history entries remain visible in the vehicle's timeline but do not inflate this summary.

Exactly 90 days is not aging; the aging threshold is crossed on day 91. The API calculates age using the configured dealership time zone, not the manager's browser time zone.

## 3. Search, filter, sort, and page inventory

1. Select **All inventory** to browse records or **Aging stock** to see active, known-age records at least 91 days old.
2. Search by any part of a VIN, stock number, make, or model. Text search is case-insensitive.
3. Optionally select a catalog Make and its dependent Model, and set an inclusive arrival-date range (From/To). These filters combine with AND semantics; model year remains a vehicle detail, not an inventory-list filter.
4. Select **Active**, **Inactive**, or **All vehicles**. The Aging Stock view always uses active stock.
5. Choose Arrival date, Stock age, or Asking price and a sort direction, then choose **Apply**.
6. Use the page controls at the bottom to move through bounded result pages. Empty searches show a clear message and allow the filters to be cleared.

The API defaults to 50 results per page and caps a page at 100. Unknown/future arrival dates are shown as unknown and placed last for age/date sorting.

## 4. Add a vehicle

1. Choose **Add vehicle**.
2. Enter a 17-character VIN (letters and digits only; VIN letters I, O, and Q are not accepted). The application trims and uppercases the VIN.
3. Select a Make and its Model, or choose **Add new…** to enter a missing name pair. New catalog values are persisted only after a successful vehicle save. Enter model year, an arrival date no later than the dealership's current local date, and a positive asking price.
4. Stock number is optional.
5. The asking-price input uses integer minor units. For USD, `$25,990.00` is `2599000`.
6. Choose **Add vehicle**. A successful API response closes the form and refreshes the inventory. A failed request leaves the form open and displays a validation/API error; it is never represented as saved.

The model year must be at least 1886 and no later than the dealership-local current year plus one. VIN uniqueness includes inactive vehicles, so a removed VIN cannot be re-created.

## 5. Edit or deactivate a vehicle

- Select **Edit** to change the vehicle's writable details. The VIN remains normalized, and a duplicate VIN returns a conflict.
- Select **Remove** to soft-deactivate the vehicle. Confirm the prompt to proceed. The record remains available in the Inactive view and its action history is retained.
- A repeated deactivation is safe and does not delete data.

## 6. Record and review actions

1. Select **Actions** on a vehicle.
2. The history is displayed oldest to newest; the newest entry is marked **Current**.
3. To start a first action, the vehicle must be active and older than 90 days.
4. Enter a short action description (1–250 trimmed characters), select Planned, In progress, On hold, or Completed, and optionally add a note (up to 1,000 characters) and target date.
5. Choose **Append to history**. A successful update adds a new immutable entry; it does not overwrite the prior action. The current-action summary is refreshed.
6. Later updates may be appended even after a vehicle de-ages or is deactivated. Existing history remains readable.

Eligibility and validation are enforced by the API. A rejected append shows the error and does not add a success state.

## 7. API examples

```powershell
$api = 'http://localhost:5096/api/v1'
Invoke-RestMethod "$api/dashboard/summary"
Invoke-RestMethod "$api/vehicles?status=active&minAgeDays=91&sortBy=stockAgeDays&sortDirection=desc"
Invoke-RestMethod "$api/catalog/makes"
Invoke-RestMethod "$api/vehicles?fromDate=2026-01-01&toDate=2026-01-31"
```

Create a vehicle:

```powershell
$vehicle = @{
  vin = '1HGCM82633A004353'
  stockNumber = 'HND-005'
  make = 'Honda'
  model = 'Accord'
  modelYear = 2025
  arrivalDate = '2025-01-15'
  askingPriceMinorUnits = 2599000
}
Invoke-RestMethod "$api/vehicles" -Method Post -ContentType 'application/json' -Body ($vehicle | ConvertTo-Json)
```

Vehicle-specific actions use `GET`/`POST $api/vehicles/{vehicleId}/actions`; the OpenAPI document is available at `http://localhost:5096/openapi/v1.json` in Development.

## 8. Troubleshooting and data safety

- **Dashboard unavailable**: confirm `/healthz` returns healthy and the API terminal has no startup/migration error.
- **Browser reports a CORS error**: confirm Angular is at `http://localhost:4200` and that origin is present in `Cors:AllowedOrigins`.
- **Port changed**: update the client base URL, launch profile, and CORS origins.
- **Vehicle write rejected**: read the field-specific error. Check VIN characters/uniqueness, model year, arrival date, and positive minor-unit price.
- **No demo seed after restart**: Development seed data is inserted only when there are no vehicles; it is not restored over an existing database.
- **Keep your work**: the SQLite file is durable. Back it up before intentionally removing or replacing it.

## 9. Scope and performance boundary

The application is an interview/demo system for one configured dealership, without authentication or authorization. Do not expose it publicly as a production service. The included benchmark seeds 5,000 vehicles and measures a filtered/sorted API response under the in-process integration host; it does not establish browser rendering time, requests per second, concurrent-user capacity, or production availability.

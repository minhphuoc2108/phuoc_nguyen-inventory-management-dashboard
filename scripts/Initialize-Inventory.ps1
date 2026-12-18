param(
    [string]$BaseUrl = "http://localhost:5096",
    [string]$ManagerId = $env:INVENTORY_MANAGER_ID,
    [string]$ApiKey = $env:INVENTORY_API_KEY,
    [string]$DealershipId = $env:INVENTORY_DEALERSHIP_ID
)

$ErrorActionPreference = "Stop"
$csvPath = Join-Path $PSScriptRoot "..\samples\vehicles-100.csv"
$baseUri = $BaseUrl.TrimEnd("/")
$dealershipUri = "$baseUri/api/v1/dealerships/$DealershipId"
Add-Type -AssemblyName System.Net.Http
$client = [System.Net.Http.HttpClient]::new()

try {
    if ([string]::IsNullOrWhiteSpace($ManagerId) -or [string]::IsNullOrWhiteSpace($ApiKey)) {
        throw "Set INVENTORY_MANAGER_ID and INVENTORY_API_KEY for the configured Development identity."
    }
    if ([string]::IsNullOrWhiteSpace($DealershipId)) {
        throw "Set INVENTORY_DEALERSHIP_ID to the authorized dealership GUID."
    }
    $client.DefaultRequestHeaders.Add("X-Manager-Id", $ManagerId)
    $client.DefaultRequestHeaders.Add("X-API-Key", $ApiKey)

    $healthResponse = $client.GetAsync("$baseUri/health/ready").GetAwaiter().GetResult()
    if (-not $healthResponse.IsSuccessStatusCode) {
        throw "The API health check failed with HTTP $([int]$healthResponse.StatusCode)."
    }

    $inventoryResponse = $client.GetAsync("$dealershipUri/vehicles?status=all&pageSize=1").GetAwaiter().GetResult()
    $inventoryBody = $inventoryResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    if (-not $inventoryResponse.IsSuccessStatusCode) {
        throw "Could not inspect inventory (HTTP $([int]$inventoryResponse.StatusCode)): $inventoryBody"
    }

    $inventory = $inventoryBody | ConvertFrom-Json
    if ($inventory.totalCount -ne 0) {
        Write-Output "Initialization skipped: inventory already contains $($inventory.totalCount) vehicles."
        Write-Output "The script imports only into an empty inventory to prevent duplicate or unintended records."
        exit 0
    }

    if (-not (Test-Path -LiteralPath $csvPath)) {
        throw "Sample CSV not found at '$csvPath'."
    }

    $form = [System.Net.Http.MultipartFormDataContent]::new()
    $fileStream = [System.IO.File]::OpenRead($csvPath)
    $fileContent = [System.Net.Http.StreamContent]::new($fileStream)
    $fileContent.Headers.ContentType = [System.Net.Http.Headers.MediaTypeHeaderValue]::Parse("text/csv")
    $form.Add($fileContent, "file", [System.IO.Path]::GetFileName($csvPath))
    try {
        $importResponse = $client.PostAsync("$dealershipUri/vehicles/import", $form).GetAwaiter().GetResult()
        $importBody = $importResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        if (-not $importResponse.IsSuccessStatusCode) {
            throw "CSV import failed (HTTP $([int]$importResponse.StatusCode)): $importBody"
        }
    }
    finally {
        $form.Dispose()
        $fileStream.Dispose()
    }

    $result = $importBody | ConvertFrom-Json
    Write-Output "Imported $($result.importedCount) sample vehicles from '$csvPath'."
}
finally {
    $client.Dispose()
}

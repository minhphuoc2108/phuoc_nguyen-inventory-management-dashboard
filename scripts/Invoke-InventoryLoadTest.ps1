param(
    [string]$BaseUrl = "http://localhost:5096",
    [string]$ManagerId = $env:INVENTORY_MANAGER_ID,
    [string]$ApiKey = $env:INVENTORY_API_KEY,
    [string]$DealershipId = $env:INVENTORY_DEALERSHIP_ID,
    [string]$DatabasePath,
    [ValidateRange(1000, 999999)]
    [int]$DatasetSize = 100000,
    [ValidateRange(1, 1000)]
    [int]$Concurrency = 100,
    [ValidateRange(100, 1000000)]
    [int]$RequestCount = 1000
)

$ErrorActionPreference = "Stop"
if ([string]::IsNullOrWhiteSpace($ManagerId) -or [string]::IsNullOrWhiteSpace($ApiKey)) {
    throw "Set INVENTORY_MANAGER_ID and INVENTORY_API_KEY for the configured Development identity."
}
if ([string]::IsNullOrWhiteSpace($DealershipId)) {
    throw "Set INVENTORY_DEALERSHIP_ID to the authorized dealership GUID."
}
if ($DatasetSize + [Math]::Ceiling($RequestCount / 10.0) -gt 999999) {
    throw "DatasetSize plus expected write requests must not exceed 999,999 VINs."
}
if ($RequestCount % 10 -ne 0) {
    throw "RequestCount must be a multiple of 10 so the workload mix is exactly 90/10."
}

$baseUri = $BaseUrl.TrimEnd("/")
$dealershipUri = "$baseUri/api/v1/dealerships/$DealershipId"
$inventoryUri = "$dealershipUri/vehicles"
$healthUri = "$baseUri/health/ready"
Add-Type -AssemblyName System.Net.Http

$runnerSource = @"
using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

public sealed class InventoryLoadResult
{
    public int Index { get; set; }
    public int StatusCode { get; set; }
    public long ElapsedMilliseconds { get; set; }
    public string Error { get; set; }
}

public static class InventoryLoadRunner
{
    public static InventoryLoadResult[] Execute(
        string baseUrl, string managerId, string apiKey, string dealershipId,
        int concurrency, int requestCount, int firstWriteSequence)
    {
        return ExecuteAsync(baseUrl, managerId, apiKey, dealershipId,
            concurrency, requestCount, firstWriteSequence).GetAwaiter().GetResult();
    }

    private static async Task<InventoryLoadResult[]> ExecuteAsync(
        string baseUrl, string managerId, string apiKey, string dealershipId,
        int concurrency, int requestCount, int firstWriteSequence)
    {
        using (var handler = new HttpClientHandler())
        using (var client = new HttpClient(handler))
        using (var gate = new SemaphoreSlim(concurrency))
        {
            client.Timeout = TimeSpan.FromSeconds(60);
            client.DefaultRequestHeaders.Add("X-Manager-Id", managerId);
            client.DefaultRequestHeaders.Add("X-API-Key", apiKey);
            var tasks = Enumerable.Range(0, requestCount)
                .Select(index => ExecuteOneAsync(client, gate, baseUrl, dealershipId,
                    index, firstWriteSequence))
                .ToArray();
            return await Task.WhenAll(tasks).ConfigureAwait(false);
        }
    }

    private static async Task<InventoryLoadResult> ExecuteOneAsync(
        HttpClient client, SemaphoreSlim gate, string baseUrl, string dealershipId,
        int index, int firstWriteSequence)
    {
        var result = new InventoryLoadResult { Index = index };
        await gate.WaitAsync().ConfigureAwait(false);
        var stopwatch = Stopwatch.StartNew();
        try
        {
            HttpRequestMessage request;
            if (index % 10 == 0)
            {
                var sequence = firstWriteSequence + (index / 10);
                var vin = "1HGCM82633A" + sequence.ToString("D6", CultureInfo.InvariantCulture);
                var arrivalDate = DateTime.UtcNow.Date.AddDays(-120).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var body = "{\"vin\":\"" + vin + "\",\"stockNumber\":\"LOAD-" +
                    sequence.ToString(CultureInfo.InvariantCulture) +
                    "\",\"make\":\"Honda\",\"model\":\"Civic\",\"vehicleType\":\"Sedan\",\"modelYear\":2022,\"arrivalDate\":\"" +
                    arrivalDate + "\",\"askingPriceMinorUnits\":2599000}";
                request = new HttpRequestMessage(HttpMethod.Post,
                    baseUrl + "/api/v1/dealerships/" + dealershipId + "/vehicles");
                request.Content = new StringContent(body, Encoding.UTF8, "application/json");
            }
            else
            {
                request = new HttpRequestMessage(HttpMethod.Get,
                    baseUrl + "/api/v1/dealerships/" + dealershipId +
                    "/vehicles?status=active&pageSize=50&sortBy=arrivalDate&sortDirection=desc");
            }

            using (request)
            using (var response = await client.SendAsync(request).ConfigureAwait(false))
            {
                result.StatusCode = (int)response.StatusCode;
                await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            result.Error = exception.GetType().Name + ": " + exception.Message;
        }
        finally
        {
            stopwatch.Stop();
            result.ElapsedMilliseconds = stopwatch.ElapsedMilliseconds;
            gate.Release();
        }

        return result;
    }
}
"@
Add-Type -TypeDefinition $runnerSource -Language CSharp `
    -ReferencedAssemblies ([System.Net.Http.HttpClient].Assembly.Location)

$client = [System.Net.Http.HttpClient]::new()
$client.Timeout = [TimeSpan]::FromSeconds(60)
$client.DefaultRequestHeaders.Add("X-Manager-Id", $ManagerId)
$client.DefaultRequestHeaders.Add("X-API-Key", $ApiKey)
$temporaryCsv = Join-Path ([System.IO.Path]::GetTempPath()) ("inventory-load-" + [Guid]::NewGuid().ToString("N") + ".csv")
$databaseBytesBefore = $null
$walBytesBefore = $null
$serverProcess = $null
$serverCpuBefore = $null
$serverWorkingSetBefore = $null
$stopwatch = [System.Diagnostics.Stopwatch]::new()

function Get-InventoryCount {
    $response = $client.GetAsync("$inventoryUri`?status=all&pageSize=1").GetAwaiter().GetResult()
    $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
    if (-not $response.IsSuccessStatusCode) {
        throw "Inventory query failed with HTTP $([int]$response.StatusCode): $body"
    }
    return [int](($body | ConvertFrom-Json).totalCount)
}

function Get-Percentile([long[]]$Values, [double]$Percentile) {
    if ($Values.Count -eq 0) { return $null }
    $sorted = @($Values | Sort-Object)
    $index = [Math]::Max(0, [Math]::Ceiling($Percentile * $sorted.Count) - 1)
    return [long]$sorted[$index]
}

function Get-SqliteBusyFailureCount {
    $metrics = $client.GetStringAsync("$baseUri/metrics").GetAwaiter().GetResult()
    $match = [regex]::Match($metrics, '(?m)^inventory_sqlite_busy_failures_total\s+(\d+)\s*$')
    if (-not $match.Success) {
        throw "The API metrics response did not include the SQLite busy-failure counter."
    }
    return [long]$match.Groups[1].Value
}

try {
    $ready = $client.GetAsync($healthUri).GetAwaiter().GetResult()
    if (-not $ready.IsSuccessStatusCode) {
        throw "Readiness check failed with HTTP $([int]$ready.StatusCode)."
    }

    $existingCount = Get-InventoryCount
    if ($existingCount -ne 0) {
        throw "The authorized dealership already contains $existingCount vehicles. Use a new empty Development database and disable demo seeding."
    }

    Write-Output "Creating $DatasetSize vehicles through the bounded CSV import API..."
    for ($start = 0; $start -lt $DatasetSize; $start += 1000) {
        $count = [Math]::Min(1000, $DatasetSize - $start)
        $csv = [System.Text.StringBuilder]::new()
        [void]$csv.AppendLine("VIN,StockNumber,Make,Model,VehicleType,ModelYear,ArrivalDate,AskingPrice")
        for ($offset = 0; $offset -lt $count; $offset++) {
            $number = $start + $offset + 1
            $vin = "1HGCM82633A" + $number.ToString("D6")
            $arrivalDate = (Get-Date).Date.AddDays(-(($number % 180) + 1)).ToString("yyyy-MM-dd")
            [void]$csv.AppendLine("$vin,LOAD-$number,Honda,Civic,Sedan,2022,$arrivalDate,25990.00")
        }

        [System.IO.File]::WriteAllText(
            $temporaryCsv,
            $csv.ToString(),
            [System.Text.UTF8Encoding]::new($false))
        $form = [System.Net.Http.MultipartFormDataContent]::new()
        $stream = [System.IO.File]::OpenRead($temporaryCsv)
        $fileContent = [System.Net.Http.StreamContent]::new($stream)
        $fileContent.Headers.ContentType = [System.Net.Http.Headers.MediaTypeHeaderValue]::Parse("text/csv")
        $form.Add($fileContent, "file", "inventory-load.csv")
        try {
            $response = $client.PostAsync("$inventoryUri/import", $form).GetAwaiter().GetResult()
            $body = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
            if (-not $response.IsSuccessStatusCode) {
                throw "Import batch starting at row $($start + 1) failed with HTTP $([int]$response.StatusCode): $body"
            }
        }
        finally {
            $form.Dispose()
            $stream.Dispose()
        }
    }

    $actualCount = Get-InventoryCount
    if ($actualCount -ne $DatasetSize) {
        throw "Dataset verification failed: expected $DatasetSize vehicles, found $actualCount."
    }

    if (-not [string]::IsNullOrWhiteSpace($DatabasePath)) {
        if (Test-Path -LiteralPath $DatabasePath) {
            $databaseBytesBefore = (Get-Item -LiteralPath $DatabasePath).Length
        }
        if (Test-Path -LiteralPath "$DatabasePath-wal") {
            $walBytesBefore = (Get-Item -LiteralPath "$DatabasePath-wal").Length
        }
    }
    $sqliteBusyFailuresBefore = Get-SqliteBusyFailureCount

    try {
        $port = ([Uri]$BaseUrl).Port
        $listener = Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction Stop |
            Select-Object -First 1
        $serverProcess = Get-Process -Id $listener.OwningProcess -ErrorAction Stop
        $serverCpuBefore = $serverProcess.TotalProcessorTime.TotalSeconds
        $serverWorkingSetBefore = $serverProcess.WorkingSet64
    }
    catch {
        Write-Warning "Could not inspect the API process resource usage: $($_.Exception.Message)"
    }

    $writeRequests = [int][Math]::Ceiling($RequestCount / 10.0)
    $firstWriteSequence = $DatasetSize + 1
    Write-Output "Running $RequestCount requests with concurrency $Concurrency (90% reads, 10% vehicle creates)..."
    $stopwatch.Start()
    $results = [InventoryLoadRunner]::Execute(
        $baseUri, $ManagerId, $ApiKey, $DealershipId,
        $Concurrency, $RequestCount, $firstWriteSequence)
    $stopwatch.Stop()

    if ($serverProcess) {
        $serverProcess.Refresh()
        $serverCpuSeconds = $serverProcess.TotalProcessorTime.TotalSeconds - $serverCpuBefore
        $serverWorkingSetAfter = $serverProcess.WorkingSet64
        $serverCpuPercent = [Math]::Round(
            100 * $serverCpuSeconds / ([Math]::Max($stopwatch.Elapsed.TotalSeconds, 0.001) * [Math]::Max([Environment]::ProcessorCount, 1)),
            2)
    }
    else {
        $serverCpuSeconds = $null
        $serverCpuPercent = $null
        $serverWorkingSetAfter = $null
    }

    $readResults = @($results | Where-Object { $_.Index % 10 -ne 0 })
    $writeResults = @($results | Where-Object { $_.Index % 10 -eq 0 })
    $failedResults = @($results | Where-Object { $_.StatusCode -lt 200 -or $_.StatusCode -ge 300 })
    $readLatencies = [long[]]@($readResults | ForEach-Object { $_.ElapsedMilliseconds })
    $writeLatencies = [long[]]@($writeResults | ForEach-Object { $_.ElapsedMilliseconds })
    $allLatencies = [long[]]@($results | ForEach-Object { $_.ElapsedMilliseconds })
    $requestsPerSecond = [Math]::Round($RequestCount / [Math]::Max($stopwatch.Elapsed.TotalSeconds, 0.001), 2)
    $walBytesAfter = $null
    $databaseBytesAfter = $null
    $sqliteBusyFailuresAfter = Get-SqliteBusyFailureCount
    if (-not [string]::IsNullOrWhiteSpace($DatabasePath) -and (Test-Path -LiteralPath $DatabasePath)) {
        $databaseBytesAfter = (Get-Item -LiteralPath $DatabasePath).Length
    }
    if (-not [string]::IsNullOrWhiteSpace($DatabasePath) -and (Test-Path -LiteralPath "$DatabasePath-wal")) {
        $walBytesAfter = (Get-Item -LiteralPath "$DatabasePath-wal").Length
    }

    $report = [ordered]@{
        startedAtUtc = [DateTime]::UtcNow.AddSeconds(-$stopwatch.Elapsed.TotalSeconds).ToString("o")
        baseUrl = $BaseUrl
        datasetSize = $DatasetSize
        concurrentClients = $Concurrency
        requestCount = $RequestCount
        readWriteMix = "90/10"
        durationSeconds = [Math]::Round($stopwatch.Elapsed.TotalSeconds, 3)
        throughputRequestsPerSecond = $requestsPerSecond
        failedRequests = $failedResults.Count
        sqliteBusyOrLockedFailures = @($failedResults | Where-Object {
            $_.Error -match "(?i)busy|locked|database is locked" }).Count
        sqliteBusyFailuresDuringWorkload = ($sqliteBusyFailuresAfter - $sqliteBusyFailuresBefore)
        failureDetails = @($failedResults | Select-Object -First 20 | ForEach-Object {
            [ordered]@{ index = $_.Index; statusCode = $_.StatusCode; error = $_.Error }
        })
        readLatencyMilliseconds = [ordered]@{
            p50 = Get-Percentile $readLatencies 0.50
            p95 = Get-Percentile $readLatencies 0.95
            p99 = Get-Percentile $readLatencies 0.99
        }
        writeLatencyMilliseconds = [ordered]@{
            p50 = Get-Percentile $writeLatencies 0.50
            p95 = Get-Percentile $writeLatencies 0.95
            p99 = Get-Percentile $writeLatencies 0.99
        }
        allRequestLatencyMilliseconds = [ordered]@{
            p50 = Get-Percentile $allLatencies 0.50
            p95 = Get-Percentile $allLatencies 0.95
            p99 = Get-Percentile $allLatencies 0.99
        }
        readP95Below200Milliseconds = ((Get-Percentile $readLatencies 0.95) -lt 200)
        meetsMinimumBenchmarkWorkload = ($DatasetSize -ge 100000 -and $Concurrency -ge 100 -and $RequestCount -ge 1000)
        performanceTargetPassed = ($DatasetSize -ge 100000 -and $Concurrency -ge 100 -and $RequestCount -ge 1000 -and
            $failedResults.Count -eq 0 -and (Get-Percentile $readLatencies 0.95) -lt 200)
        serverCpuSeconds = $serverCpuSeconds
        serverCpuPercentOfMachine = $serverCpuPercent
        serverWorkingSetBeforeBytes = $serverWorkingSetBefore
        serverWorkingSetAfterBytes = $serverWorkingSetAfter
        databasePath = $DatabasePath
        databaseBytesBeforeWorkload = $databaseBytesBefore
        databaseBytesAfterWorkload = $databaseBytesAfter
        walBytesBeforeWorkload = $walBytesBefore
        walBytesAfterWorkload = $walBytesAfter
        os = [System.Runtime.InteropServices.RuntimeInformation]::OSDescription
        processorCount = [Environment]::ProcessorCount
        dotnetRuntime = [Environment]::Version.ToString()
        powershellVersion = $PSVersionTable.PSVersion.ToString()
    }
    $reportPath = Join-Path (Get-Location) ("inventory-load-report-" + (Get-Date -Format "yyyyMMdd-HHmmss") + ".json")
    $report | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $reportPath -Encoding UTF8
    $report | ConvertTo-Json -Depth 8
    Write-Output "Report written to $reportPath"

    if ($failedResults.Count -gt 0) {
        throw "$($failedResults.Count) of $RequestCount workload requests failed."
    }
}
finally {
    $client.Dispose()
    if (Test-Path -LiteralPath $temporaryCsv) {
        Remove-Item -LiteralPath $temporaryCsv -Force
    }
}

using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace InventoryDashboard.Api.Diagnostics;

public sealed class ApiTelemetry : IDisposable
{
    private readonly Meter _meter = new("InventoryDashboard.Api", "1.0.0");
    private readonly ConcurrentDictionary<(string Method, int StatusCode), long> _requestCounts = new();
    private readonly ConcurrentDictionary<(string Method, int StatusCode), double> _durationTotals = new();
    private readonly Counter<long> _requestCounter;
    private readonly Counter<long> _sqliteBusyFailureCounter;
    private readonly Histogram<double> _requestDuration;
    private long _sqliteBusyFailures;

    public ApiTelemetry()
    {
        _requestCounter = _meter.CreateCounter<long>("http.server.request.count");
        _sqliteBusyFailureCounter = _meter.CreateCounter<long>("inventory.sqlite.busy.failure.count");
        _requestDuration = _meter.CreateHistogram<double>("http.server.request.duration", "ms");
    }

    public void RecordSqliteBusyFailure()
    {
        Interlocked.Increment(ref _sqliteBusyFailures);
        _sqliteBusyFailureCounter.Add(1);
    }

    public void RecordRequest(string method, int statusCode, double durationMilliseconds)
    {
        var key = (method, statusCode);
        _requestCounts.AddOrUpdate(key, 1, (_, current) => current + 1);
        _durationTotals.AddOrUpdate(key, durationMilliseconds, (_, current) => current + durationMilliseconds);
        _requestCounter.Add(1,
            new KeyValuePair<string, object?>("http.request.method", method),
            new KeyValuePair<string, object?>("http.response.status_code", statusCode));
        _requestDuration.Record(durationMilliseconds,
            new KeyValuePair<string, object?>("http.request.method", method),
            new KeyValuePair<string, object?>("http.response.status_code", statusCode));
    }

    public string RenderPrometheusMetrics()
    {
        var lines = new List<string>
        {
            "# TYPE http_server_requests_total counter",
            "# TYPE inventory_sqlite_busy_failures_total counter",
            FormattableString.Invariant($"inventory_sqlite_busy_failures_total {Interlocked.Read(ref _sqliteBusyFailures)}")
        };
        foreach (var item in _requestCounts.OrderBy(item => item.Key.Method).ThenBy(item => item.Key.StatusCode))
        {
            lines.Add(FormattableString.Invariant(
                $"http_server_requests_total{{method=\"{item.Key.Method}\",status=\"{item.Key.StatusCode}\"}} {item.Value}"));
        }

        lines.Add("# TYPE http_server_request_duration_milliseconds_sum counter");
        foreach (var item in _durationTotals.OrderBy(item => item.Key.Method).ThenBy(item => item.Key.StatusCode))
        {
            lines.Add(FormattableString.Invariant(
                $"http_server_request_duration_milliseconds_sum{{method=\"{item.Key.Method}\",status=\"{item.Key.StatusCode}\"}} {item.Value:F3}"));
        }

        return string.Join(Environment.NewLine, lines) + Environment.NewLine;
    }

    public void Dispose() => _meter.Dispose();
}

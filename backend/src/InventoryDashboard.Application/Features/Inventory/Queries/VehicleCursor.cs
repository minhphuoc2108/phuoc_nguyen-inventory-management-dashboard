using System.Text;
using System.Text.Json;

namespace InventoryDashboard.Application.Features.Inventory.Queries;

public sealed record VehicleCursor(
    string SortBy,
    string SortDirection,
    Guid Id,
    DateOnly? ArrivalDate,
    long AskingPriceMinorUnits,
    bool HasUnknownAge,
    string? TextValue = null,
    int? IntValue = null,
    bool? BoolValue = null)
{
    private const int MaximumEncodedLength = 2048;

    public bool HasRequiredSortValue => SortBy switch
    {
        "make" or "vin" => TextValue is not null,
        "vehicleType" or "modelYear" => IntValue.HasValue,
        "status" => BoolValue.HasValue,
        "stockAgeDays" or "arrivalDate" or "askingPrice" => true,
        _ => false
    };

    public string Encode()
    {
        var encoded = Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(this));
        return encoded.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static bool TryDecode(string value, out VehicleCursor? cursor)
    {
        cursor = null;
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaximumEncodedLength)
        {
            return false;
        }

        var base64 = value.Replace('-', '+').Replace('_', '/');
        base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
        try
        {
            cursor = JsonSerializer.Deserialize<VehicleCursor>(Convert.FromBase64String(base64));
            return cursor is not null && cursor.Id != Guid.Empty;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

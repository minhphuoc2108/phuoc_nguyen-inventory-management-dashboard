using InventoryDashboard.Application.Features.Inventory.Contracts;

namespace InventoryDashboard.Application.Abstractions;

public enum ApplicationFailureKind
{
    Validation,
    NotFound,
    Conflict,
    PayloadTooLarge
}

public sealed class ApplicationFailure : Exception
{
    public ApplicationFailure(
        ApplicationFailureKind kind,
        string code,
        string message,
        IReadOnlyDictionary<string, string[]>? errors = null,
        IReadOnlyList<VehicleImportError>? importErrors = null)
        : base(message)
    {
        Kind = kind;
        Code = code;
        Errors = errors;
        ImportErrors = importErrors;
    }

    public ApplicationFailureKind Kind { get; }
    public string Code { get; }
    public IReadOnlyDictionary<string, string[]>? Errors { get; }
    public IReadOnlyList<VehicleImportError>? ImportErrors { get; }

    public static ApplicationFailure Validation(IReadOnlyDictionary<string, string[]> errors) =>
        new(ApplicationFailureKind.Validation, "validation_error", "One or more fields are invalid.", errors);

    public static ApplicationFailure NotFound(string code, string message) =>
        new(ApplicationFailureKind.NotFound, code, message);

    public static ApplicationFailure Conflict(string code, string message) =>
        new(ApplicationFailureKind.Conflict, code, message);

    public static ApplicationFailure Import(
        ApplicationFailureKind kind,
        string code,
        string message,
        IReadOnlyList<VehicleImportError> errors) =>
        new(kind, code, message, importErrors: errors);
}

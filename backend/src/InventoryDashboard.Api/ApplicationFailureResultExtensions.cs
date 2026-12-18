using InventoryDashboard.Application.Abstractions;
using Microsoft.AspNetCore.Mvc;

namespace InventoryDashboard.Api;

public static class ApplicationFailureResultExtensions
{
    public static ObjectResult ToResult(this ApplicationFailure failure)
    {
        var statusCode = failure.Kind switch
        {
            ApplicationFailureKind.Validation => StatusCodes.Status400BadRequest,
            ApplicationFailureKind.NotFound => StatusCodes.Status404NotFound,
            ApplicationFailureKind.Conflict => StatusCodes.Status409Conflict,
            ApplicationFailureKind.PayloadTooLarge => StatusCodes.Status413PayloadTooLarge,
            _ => throw new ArgumentOutOfRangeException(nameof(failure))
        };
        var problem = failure.Errors is null
            ? new ProblemDetails { Status = statusCode, Title = failure.Message }
            : new ValidationProblemDetails(new Dictionary<string, string[]>(failure.Errors))
            {
                Status = statusCode,
                Title = failure.Message
            };
        problem.Extensions["code"] = failure.Code;
        if (failure.ImportErrors is not null)
        {
            problem.Extensions["importErrors"] = failure.ImportErrors;
        }

        return new ObjectResult(problem)
        {
            StatusCode = statusCode,
            ContentTypes = { "application/problem+json" }
        };
    }
}

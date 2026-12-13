using HiveDesk.BuildingBlocks.Results;
using Microsoft.AspNetCore.Http;
using HttpResult = Microsoft.AspNetCore.Http.IResult;

namespace HiveDesk.BuildingBlocks.Http;

/// <summary>Maps domain results to HTTP responses: RFC 9457 problem details for failures.</summary>
public static class ResultHttpExtensions
{
    public static HttpResult ToProblem(this Error error)
    {
        if (error.Type == ErrorType.Validation && error.Details is not null)
        {
            return TypedResults.ValidationProblem(
                error.Details.ToDictionary(kv => kv.Key, kv => kv.Value),
                detail: error.Message,
                extensions: new Dictionary<string, object?> { ["code"] = error.Code });
        }

        var status = error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.Forbidden => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status500InternalServerError,
        };
        return TypedResults.Problem(
            statusCode: status,
            title: error.Message,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }

    public static HttpResult ToHttp<T>(this Result<T> result, Func<T, HttpResult> onSuccess) =>
        result.IsSuccess ? onSuccess(result.Value) : result.Error!.ToProblem();

    public static HttpResult ToHttp(this Result result) =>
        result.IsSuccess ? TypedResults.NoContent() : result.Error!.ToProblem();
}

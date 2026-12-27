namespace Uams.Host.Common;

public sealed class DomainException(
    int statusCode,
    string code,
    string message,
    IDictionary<string, string[]>? errors = null) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
    public IDictionary<string, string[]>? Errors { get; } = errors;

    public static DomainException BadRequest(string message, string code = "invalid_request", IDictionary<string, string[]>? errors = null) =>
        new(StatusCodes.Status400BadRequest, code, message, errors);

    public static DomainException Unauthorized(string message, string code = "unauthenticated") =>
        new(StatusCodes.Status401Unauthorized, code, message);

    public static DomainException Forbidden(string message, string code = "forbidden") =>
        new(StatusCodes.Status403Forbidden, code, message);

    public static DomainException NotFound(string message, string code = "not_found") =>
        new(StatusCodes.Status404NotFound, code, message);

    public static DomainException Conflict(string message, string code = "conflict") =>
        new(StatusCodes.Status409Conflict, code, message);

    public static DomainException Domain(string message, string code = "domain_error") =>
        new(StatusCodes.Status422UnprocessableEntity, code, message);
}

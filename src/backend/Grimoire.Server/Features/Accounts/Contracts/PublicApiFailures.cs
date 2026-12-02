using System.Text.Json.Serialization;

namespace Grimoire.Server.Features.Accounts.Contracts;

/// <summary>
/// The <c>/api/v1</c> failure writer: the <c>{"errors":{...}}</c> envelopes with fixed
/// detail strings. Accounts writes these for every bearer policy failure, so an
/// <c>/api/v1</c> operation never writes its own authentication or authorization answer.
/// </summary>
public static class PublicApiFailures
{
    /// <summary>The <c>401</c> detail, for a missing, invalid, or unresolvable token.</summary>
    public const string InvalidTokenDetail = "A valid bearer access token is required.";

    /// <summary>The scope <c>403</c> detail.</summary>
    public const string InsufficientScopeDetail = "The access token does not grant the required scopes.";

    /// <summary>The administrator <c>403</c> detail.</summary>
    public const string AdministratorRequiredDetail = "This endpoint requires an internal admin user.";

    /// <summary>
    /// The detail of any other <c>403</c>, such as a missing product capability: the generic
    /// status-message envelope.
    /// </summary>
    public const string ForbiddenDetail = "Forbidden";

    /// <summary>The <c>WWW-Authenticate</c> value of the <c>401</c>.</summary>
    public const string InvalidTokenChallenge = "Bearer error=\"invalid_token\"";

    /// <summary>The <c>WWW-Authenticate</c> value of the scope <c>403</c>.</summary>
    public const string InsufficientScopeChallenge = "Bearer error=\"insufficient_scope\"";

    /// <summary>
    /// <c>401</c>, <c>WWW-Authenticate: Bearer error="invalid_token"</c>, and
    /// <c>errors.detail</c>.
    /// </summary>
    public static Task WriteInvalidTokenAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.Headers.WWWAuthenticate = InvalidTokenChallenge;
        return WriteAsync(context, StatusCodes.Status401Unauthorized, Errors(InvalidTokenDetail));
    }

    /// <summary>
    /// <c>403</c>, <c>WWW-Authenticate: Bearer error="insufficient_scope"</c>,
    /// <c>errors.detail</c>, and <c>errors.required_scopes</c> listing
    /// <paramref name="requiredScopes"/>.
    /// </summary>
    public static Task WriteInsufficientScopeAsync(HttpContext context, IReadOnlyList<string> requiredScopes)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requiredScopes);

        context.Response.Headers.WWWAuthenticate = InsufficientScopeChallenge;
        return WriteAsync(context, StatusCodes.Status403Forbidden, Errors(InsufficientScopeDetail, requiredScopes));
    }

    /// <summary><c>403</c> with <c>errors.detail</c> and no challenge.</summary>
    public static Task WriteAdministratorRequiredAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return WriteAsync(context, StatusCodes.Status403Forbidden, Errors(AdministratorRequiredDetail));
    }

    /// <summary><c>403</c> with the generic <c>errors.detail</c> and no challenge.</summary>
    public static Task WriteForbiddenAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return WriteAsync(context, StatusCodes.Status403Forbidden, Errors(ForbiddenDetail));
    }

    /// <summary>The generic <c>404</c> detail, the status-message envelope.</summary>
    public const string NotFoundDetail = "Not Found";

    /// <summary><c>400</c> with <paramref name="detail"/> as <c>errors.detail</c>.</summary>
    public static Task WriteBadRequestAsync(HttpContext context, string detail)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(detail);

        return WriteAsync(context, StatusCodes.Status400BadRequest, Errors(detail));
    }

    /// <summary><c>404</c> with <paramref name="detail"/>, by default <see cref="NotFoundDetail"/>, as <c>errors.detail</c>.</summary>
    public static Task WriteNotFoundAsync(HttpContext context, string detail = NotFoundDetail)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(detail);

        return WriteAsync(context, StatusCodes.Status404NotFound, Errors(detail));
    }

    /// <summary>
    /// <c>503</c> with <paramref name="detail"/> as <c>errors.detail</c> and, when given, the fixed
    /// <paramref name="reason"/> token as <c>errors.reason</c>.
    /// </summary>
    public static Task WriteServiceUnavailableAsync(HttpContext context, string detail, string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(detail);
        if (reason is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        }

        return WriteAsync(context, StatusCodes.Status503ServiceUnavailable, Errors(detail, reason: reason));
    }

    /// <summary>The <c>409</c> detail, the status-message envelope.</summary>
    public const string ConflictDetail = "Conflict";

    /// <summary><c>409</c> with <paramref name="detail"/>, by default <see cref="ConflictDetail"/>, as <c>errors.detail</c>.</summary>
    public static Task WriteConflictAsync(HttpContext context, string detail = ConflictDetail)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(detail);

        return WriteAsync(context, StatusCodes.Status409Conflict, Errors(detail));
    }

    /// <summary>The <c>415</c> detail, the status-message envelope.</summary>
    public const string UnsupportedMediaTypeDetail = "Unsupported Media Type";

    /// <summary><c>415</c> with <paramref name="detail"/>, by default <see cref="UnsupportedMediaTypeDetail"/>, as <c>errors.detail</c>.</summary>
    public static Task WriteUnsupportedMediaTypeAsync(HttpContext context, string detail = UnsupportedMediaTypeDetail)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(detail);

        return WriteAsync(context, StatusCodes.Status415UnsupportedMediaType, Errors(detail));
    }

    /// <summary>
    /// <c>422</c> with each refused field's messages under <c>errors</c>, keyed by the
    /// field's snake_case name. The caller supplies fixed message strings, never the
    /// refused values.
    /// </summary>
    public static Task WriteUnprocessableEntityAsync(
        HttpContext context,
        IReadOnlyDictionary<string, IReadOnlyList<string>> errors)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Count == 0)
        {
            throw new ArgumentException("A validation failure names at least one field.", nameof(errors));
        }

        context.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        return context.Response.WriteAsJsonAsync(
            new PublicApiValidationErrorResponse(errors),
            context.RequestAborted);
    }

    /// <summary>
    /// The unexpected-failure detail: the generic status message for a <c>500</c>.
    /// </summary>
    public const string InternalServerErrorDetail = "Internal Server Error";

    /// <summary>
    /// <c>500</c> with the fixed <see cref="InternalServerErrorDetail"/> as
    /// <c>errors.detail</c>; nothing from the exception reaches the body.
    /// </summary>
    public static Task WriteInternalServerErrorAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return WriteAsync(context, StatusCodes.Status500InternalServerError, Errors(InternalServerErrorDetail));
    }

    // Dictionaries rather than nested records: every type in a Contracts namespace must be
    // public, and the member names are the baseline's snake_case JSON names.
    private static Dictionary<string, object> Errors(
        string detail,
        IReadOnlyList<string>? requiredScopes = null,
        string? reason = null)
    {
        var errors = new Dictionary<string, object>(StringComparer.Ordinal) { ["detail"] = detail };
        if (requiredScopes is not null)
        {
            errors["required_scopes"] = requiredScopes;
        }

        if (reason is not null)
        {
            errors["reason"] = reason;
        }

        return errors;
    }

    private static Task WriteAsync(HttpContext context, int statusCode, Dictionary<string, object> errors)
    {
        context.Response.StatusCode = statusCode;
        return context.Response.WriteAsJsonAsync(
            new Dictionary<string, object>(StringComparer.Ordinal) { ["errors"] = errors },
            context.RequestAborted);
    }
}

/// <summary>
/// Documents the <c>/api/v1</c> failure envelope in the public OpenAPI document. The
/// runtime body is written by <see cref="PublicApiFailures"/> with the same members.
/// </summary>
public sealed record PublicApiErrorResponse(
    [property: JsonPropertyName("errors")] PublicApiError Errors);

/// <summary>The <c>errors</c> member of <see cref="PublicApiErrorResponse"/>.</summary>
/// <param name="Detail">The failure's fixed detail string.</param>
/// <param name="RequiredScopes">The missing scopes; present only on the scope <c>403</c>.</param>
/// <param name="Reason">A fixed reason token; present only on a <c>503</c> that names why the service is unavailable.</param>
public sealed record PublicApiError(
    [property: JsonPropertyName("detail")] string Detail,
    [property: JsonPropertyName("required_scopes"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<string>? RequiredScopes = null,
    [property: JsonPropertyName("reason"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Reason = null);

/// <summary>
/// The <c>422</c> field-error envelope in the public OpenAPI document and at runtime: each
/// refused field's messages under <c>errors</c>, keyed by the field's snake_case name.
/// </summary>
public sealed record PublicApiValidationErrorResponse(
    [property: JsonPropertyName("errors")] IReadOnlyDictionary<string, IReadOnlyList<string>> Errors);

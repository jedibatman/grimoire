using System.Text.RegularExpressions;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Analytics.Internal.Entitlement;

/// <summary>
/// The validated members of a product-access update. A member that failed validation is
/// <see langword="null"/> and its message is in <see cref="Errors"/>, keyed by the member's
/// camelCase name.
/// </summary>
internal sealed record ProductAccessUpdateInput(
    string? ProductTier,
    bool? IsAdministrator,
    IReadOnlyDictionary<string, string[]> Errors);

/// <summary>A lookup's answer: the account, or the email's validation message, or neither (no match).</summary>
internal sealed record ProductAccessLookupResult(AccountAccessSubject? Subject, string? EmailError);

internal enum ProductAccessUpdateStatus
{
    /// <summary>Applied or already in place; <see cref="ProductAccessUpdateResult.Subject"/> is the account afterwards.</summary>
    Succeeded,

    /// <summary>A member is missing or invalid, the tier is unknown, or the change would remove the final administrator.</summary>
    Invalid,

    /// <summary>The identifier is malformed or names no account.</summary>
    NotFound
}

/// <param name="Status">What the update did.</param>
/// <param name="Subject">The account afterwards, on success.</param>
/// <param name="ActorAdministratorRemoved">Whether the actor no longer holds internal-administrator status.</param>
/// <param name="Errors">The validation messages, by member, when <see cref="ProductAccessUpdateStatus.Invalid"/>.</param>
internal sealed record ProductAccessUpdateResult(
    ProductAccessUpdateStatus Status,
    AccountAccessSubject? Subject,
    bool ActorAdministratorRemoved,
    IReadOnlyDictionary<string, string[]> Errors);

/// <summary>
/// The console's product-access lookup and update. It reads accounts only through
/// <see cref="IAccountAccessDirectory"/> and changes them only through
/// <see cref="IAccountAccessService"/>, whose administrators lock serializes the
/// final-administrator count with the write. It touches no analytics table, so it is not
/// gated by the analytics shape. Each call logs its outcome by internal identifier only.
/// </summary>
internal sealed partial class ProductAccessService(
    IAccountAccessDirectory directory,
    IAccountAccessService access,
    TimeProvider time,
    ILogger<ProductAccessService> logger)
{
    public const string EmailMember = "email";
    public const string ProductTierMember = "productTier";
    public const string IsAdministratorMember = "isAdministrator";

    public const int EmailMaxLength = 160;
    public const string RequiredMessage = "can't be blank";
    public const string InvalidMessage = "is invalid";
    public const string EmailFormatMessage = "must have the @ sign and no spaces";
    public const string EmailLengthMessage = "should be at most 160 character(s)";
    public const string FinalAdministratorMessage = "must leave at least one internal admin in the system";

    private const int UuidLength = 36;

    private static readonly IReadOnlyDictionary<string, string[]> NoErrors =
        new Dictionary<string, string[]>(StringComparer.Ordinal);

    /// <summary>
    /// Trims and lowercases <paramref name="email"/>, refuses one that is blank, lacks the
    /// <c>@</c> sign, holds a space, comma, or semicolon, or is longer than
    /// <see cref="EmailMaxLength"/>, and otherwise returns the account it names, if any.
    /// </summary>
    public async Task<ProductAccessLookupResult> LookupAsync(string? email, CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        var (normalized, error) = NormalizeEmail(email);
        if (normalized is null)
        {
            DiagnosticEvents.AnalyticsProductAccessLookedUp(logger, "invalid", Elapsed(started));
            return new ProductAccessLookupResult(null, error);
        }

        var subject = await directory.FindByEmailAsync(normalized, cancellationToken);
        DiagnosticEvents.AnalyticsProductAccessLookedUp(logger, subject is null ? "not_found" : "found", Elapsed(started));
        return new ProductAccessLookupResult(subject, null);
    }

    /// <summary>
    /// Applies both members to the account <paramref name="userId"/> names. The whole body,
    /// including the tier's value, is checked before the identifier, so a malformed and an
    /// unknown identifier answer alike and only for a valid body. On success the answer's
    /// access is the requested access, which is what the update left in place under the
    /// administrators lock, so a concurrent change made after it cannot leak into the answer.
    /// </summary>
    /// <param name="actorUserId">The administrator making the change.</param>
    /// <param name="userId">The route value: a 36-character hyphenated UUID, or it names no account.</param>
    /// <param name="input">The parsed body.</param>
    /// <param name="cancellationToken">Ends the call.</param>
    public async Task<ProductAccessUpdateResult> UpdateAsync(
        Guid actorUserId,
        string? userId,
        ProductAccessUpdateInput input,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        var started = time.GetTimestamp();
        var parsedId = ParseUserId(userId);
        if (input.Errors.Count > 0 || input.ProductTier is not { } tier || input.IsAdministrator is not { } isAdministrator)
        {
            Updated("invalid", actorUserId, parsedId, null, false, started);
            return Invalid(input.Errors);
        }

        if (tier is not (ProductTiers.Free or ProductTiers.Premium))
        {
            Updated("unknown_product_tier", actorUserId, parsedId, null, false, started);
            return Invalid(ProductTierMember, InvalidMessage);
        }

        var before = parsedId is { } id ? await directory.GetAsync(id, cancellationToken) : null;
        if (before is null)
        {
            Updated("user_not_found", actorUserId, parsedId, null, false, started);
            return NotFound();
        }

        var subjectId = before.UserId;
        var outcome = await access.UpdateAsync(
            subjectId,
            new AccountAccessChange(isAdministrator, tier),
            cancellationToken);
        switch (outcome)
        {
            case AccountAccessOutcome.Updated or AccountAccessOutcome.Unchanged:
                var after = before with { IsAdministrator = isAdministrator, ProductTier = tier };
                var removed = subjectId == actorUserId && !isAdministrator;
                Updated(outcome is AccountAccessOutcome.Updated ? "updated" : "unchanged", actorUserId, subjectId, after, removed, started);
                return new ProductAccessUpdateResult(ProductAccessUpdateStatus.Succeeded, after, removed, NoErrors);

            case AccountAccessOutcome.UserNotFound:
                Updated("user_not_found", actorUserId, subjectId, null, false, started);
                return NotFound();

            case AccountAccessOutcome.UnknownProductTier:
                Updated("unknown_product_tier", actorUserId, subjectId, null, false, started);
                return Invalid(ProductTierMember, InvalidMessage);

            case AccountAccessOutcome.FinalAdministrator:
                Updated("final_administrator", actorUserId, subjectId, before, false, started);
                return Invalid(IsAdministratorMember, FinalAdministratorMessage);

            default:
                throw new InvalidOperationException("The access service answered an unknown outcome.");
        }
    }

    /// <summary>The Accounts email rules, applied at the console boundary.</summary>
    public static (string? Email, string? Error) NormalizeEmail(string? value)
    {
        var normalized = value?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized))
        {
            return (null, RequiredMessage);
        }

        if (!EmailFormat().IsMatch(normalized))
        {
            return (null, EmailFormatMessage);
        }

        return normalized.Length > EmailMaxLength ? (null, EmailLengthMessage) : (normalized, null);
    }

    /// <summary>Only the 36-character hyphenated UUID form, in either case.</summary>
    public static Guid? ParseUserId(string? value) =>
        value is { Length: UuidLength } && Guid.TryParseExact(value, "D", out var id) ? id : null;

    /// <summary>The <c>free</c> tier grants no capability; <c>premium</c> grants <c>analytics</c>.</summary>
    public static IReadOnlyList<string> CapabilitiesFor(string productTier) =>
        string.Equals(productTier, ProductTiers.Premium, StringComparison.Ordinal) ? ["analytics"] : [];

    private void Updated(
        string outcome,
        Guid actorUserId,
        Guid? userId,
        AccountAccessSubject? after,
        bool actorAdministratorRemoved,
        long started)
    {
        DiagnosticEvents.AnalyticsProductAccessUpdated(
            logger,
            outcome,
            actorUserId,
            userId,
            after?.ProductTier,
            after?.IsAdministrator,
            actorAdministratorRemoved,
            Elapsed(started));
    }

    private double Elapsed(long started) => time.GetElapsedTime(started).TotalMilliseconds;

    private static ProductAccessUpdateResult Invalid(IReadOnlyDictionary<string, string[]> errors) =>
        new(ProductAccessUpdateStatus.Invalid, null, false, errors);

    private static ProductAccessUpdateResult Invalid(string member, string message) =>
        Invalid(new Dictionary<string, string[]>(StringComparer.Ordinal) { [member] = [message] });

    private static ProductAccessUpdateResult NotFound() =>
        new(ProductAccessUpdateStatus.NotFound, null, false, NoErrors);

    [GeneratedRegex(@"^[^@,;\s]+@[^@,;\s]+$", RegexOptions.CultureInvariant)]
    private static partial Regex EmailFormat();
}

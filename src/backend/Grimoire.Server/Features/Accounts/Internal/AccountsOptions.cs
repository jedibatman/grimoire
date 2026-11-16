using System.Net;
using Grimoire.Server.Features.Accounts.Internal.External;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Accounts.Internal;

/// <summary>
/// The <c>Identity</c> configuration section. <c>Issuer</c> is the origin mailed links
/// use, never the request <c>Host</c> header; it is also the issuer host that host
/// filtering accepts besides <c>localhost</c> and <c>127.0.0.1</c>.
/// </summary>
internal sealed class AccountsOptions
{
    public const string SectionName = "Identity";

    public string Issuer { get; set; } = string.Empty;

    public MailPreviewOptions MailPreview { get; set; } = new();

    public AccountRateLimitOptions RateLimits { get; set; } = new();

    /// <summary>
    /// The upstream OpenID Connect providers by slug (design Decision 9, OD-1). None is
    /// configured by default; each becomes one OpenID Connect scheme.
    /// </summary>
    public Dictionary<string, ExternalProviderOptions> ExternalProviders { get; set; } =
        new(StringComparer.Ordinal);

    /// <summary>
    /// The validated issuer's origin (scheme, host, and any non-default port) from the
    /// parsed URI, never the raw string, so mailed links carry exactly that origin.
    /// </summary>
    public string IssuerOrigin => Uri.TryCreate(Issuer, UriKind.Absolute, out var uri)
        ? uri.GetLeftPart(UriPartial.Authority)
        : throw new InvalidOperationException("Identity:Issuer is not a usable origin.");
}

internal sealed class MailPreviewOptions
{
    /// <summary>The Development-only in-memory mailbox at <c>/dev/mailbox</c>.</summary>
    public bool Enabled { get; set; }
}

/// <summary>Configurable abuse limits (design Decision 17).</summary>
internal sealed class AccountRateLimitOptions
{
    /// <summary>Access requests per client IP per minute.</summary>
    public int AccessRequestsPerMinute { get; set; } = 10;

    /// <summary>Mails per normalized email per <see cref="AccessRequestMailWindow"/>.</summary>
    public int AccessRequestMailsPerEmail { get; set; } = 3;

    public TimeSpan AccessRequestMailWindow { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Password sign-in attempts per client IP per minute, checked before any per-email work.</summary>
    public int PasswordSessionsPerMinute { get; set; } = 10;

    /// <summary>
    /// Failed verifications after which one (client IP, normalized email) pair is refused
    /// with <c>429</c> until the oldest failure leaves <see cref="PasswordFailureWindow"/>.
    /// </summary>
    public int PasswordFailuresPerClientAndEmail { get; set; } = 5;

    /// <summary>How long a failed password verification counts toward either control.</summary>
    public TimeSpan PasswordFailureWindow { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Failed verifications for one email, from any address, after which each further
    /// attempt for it waits before verification. A delay, never a refusal.
    /// </summary>
    public int PasswordDelayAfterFailures { get; set; } = 10;

    /// <summary>The first delay; it doubles with each further failure.</summary>
    public TimeSpan PasswordDelayBase { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>The longest delay.</summary>
    public TimeSpan PasswordDelayCap { get; set; } = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Email-change requests per user per <see cref="EmailChangeRequestWindow"/>, counting
    /// accepted and refused requests alike; beyond it, <c>429</c>.
    /// </summary>
    public int EmailChangeRequestsPerUser { get; set; } = 3;

    public TimeSpan EmailChangeRequestWindow { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>External sign-in and link starts per client IP per minute.</summary>
    public int ExternalStartsPerMinute { get; set; } = 20;

    /// <summary>External-approval previews per client IP per minute.</summary>
    public int ExternalApprovalPreviewsPerMinute { get; set; } = 10;

    /// <summary><c>/oauth/token</c> requests per client IP per minute.</summary>
    public int TokenRequestsPerMinute { get; set; } = 30;
}

/// <summary>
/// Fails web startup on an unusable issuer, a mail preview outside Development, or a
/// non-positive limit. Only <c>web</c> starts a host, so <c>migrate</c> never needs the
/// section.
/// </summary>
internal sealed class AccountsOptionsValidator(IHostEnvironment environment) : IValidateOptions<AccountsOptions>
{
    public ValidateOptionsResult Validate(string? name, AccountsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        if (!IsUsableIssuer(options.Issuer))
        {
            failures.Add(
                "Identity:Issuer must be an absolute http or https origin with no path, query, fragment, user info, or whitespace; " +
                "plain http is allowed only for a loopback host.");
        }

        if (options.MailPreview.Enabled && !environment.IsDevelopment())
        {
            failures.Add("Identity:MailPreview:Enabled is allowed only in the Development environment.");
        }

        var limits = options.RateLimits;
        if (limits.AccessRequestsPerMinute <= 0 ||
            limits.AccessRequestMailsPerEmail <= 0 ||
            limits.AccessRequestMailWindow <= TimeSpan.Zero ||
            limits.PasswordSessionsPerMinute <= 0 ||
            limits.PasswordFailuresPerClientAndEmail <= 0 ||
            limits.PasswordFailureWindow <= TimeSpan.Zero ||
            limits.PasswordDelayAfterFailures <= 0 ||
            limits.PasswordDelayBase <= TimeSpan.Zero ||
            limits.PasswordDelayCap < limits.PasswordDelayBase ||
            limits.EmailChangeRequestsPerUser <= 0 ||
            limits.EmailChangeRequestWindow <= TimeSpan.Zero ||
            limits.ExternalStartsPerMinute <= 0 ||
            limits.ExternalApprovalPreviewsPerMinute <= 0 ||
            limits.TokenRequestsPerMinute <= 0)
        {
            failures.Add("Identity:RateLimits values must be positive, and PasswordDelayCap must be at least PasswordDelayBase.");
        }

        failures.AddRange(ExternalProviderRules.Validate(options));

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    internal static bool IsUsableIssuer(string? issuer)
    {
        // Uri parsing trims surrounding whitespace; a usable value never needs it.
        if (string.IsNullOrEmpty(issuer) ||
            issuer.Any(static character => char.IsWhiteSpace(character) || char.IsControl(character)) ||
            !Uri.TryCreate(issuer, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            uri.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        return uri.Scheme == "https" || IsLoopback(uri.Host);
    }

    internal static bool IsLoopback(string host)
    {
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
               (IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address));
    }
}

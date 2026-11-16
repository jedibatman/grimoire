using System.Net;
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
            limits.AccessRequestMailWindow <= TimeSpan.Zero)
        {
            failures.Add("Identity:RateLimits values must be positive.");
        }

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

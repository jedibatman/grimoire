using System.Collections.Concurrent;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Accounts.Internal.Mail;

/// <summary>One rendered account message. It carries the raw link token, so it never reaches a log.</summary>
internal sealed record AccountMessage(string To, string Subject, string Text, DateTimeOffset SentAt);

/// <summary>
/// The replaceable mail boundary (design Decision 6). This child ships no SMTP adapter
/// (OD-7): Development uses the in-memory preview, tests replace the mailer with a
/// capture sink, and any other environment records that the mail was not delivered.
/// </summary>
internal interface IAccountMailer
{
    Task SendAsync(AccountMessage message, CancellationToken cancellationToken);
}

/// <summary>
/// The Development-only in-memory preview behind <c>GET /dev/mailbox</c>. Messages live
/// only in this process, so a restart loses them, as the baseline mailbox did.
/// </summary>
internal sealed class DevelopmentMailbox : IAccountMailer
{
    /// <summary>Bounds memory; the oldest message is dropped first.</summary>
    public const int Capacity = 500;

    private readonly ConcurrentQueue<AccountMessage> _messages = new();

    public Task SendAsync(AccountMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        _messages.Enqueue(message);
        while (_messages.Count > Capacity && _messages.TryDequeue(out _))
        {
        }

        return Task.CompletedTask;
    }

    /// <summary>Every held message, oldest first.</summary>
    public IReadOnlyList<AccountMessage> Messages => [.. _messages];
}

/// <summary>Outside Development no adapter exists; the mail is dropped with a fixed event.</summary>
internal sealed class UndeliveredAccountMailer(ILoggerFactory loggers) : IAccountMailer
{
    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory);

    public Task SendAsync(AccountMessage message, CancellationToken cancellationToken)
    {
        TargetDiagnosticEvents.AccountMailUndelivered(_events);
        return Task.CompletedTask;
    }
}

/// <summary>
/// The baseline message text (design Decision 6), rendered in the user's saved locale.
/// Both supported locales are English, so the text is the same for each.
/// </summary>
internal static class AccountMessages
{
    public static AccountMessage MagicLink(string to, bool confirmed, string url, DateTimeOffset sentAt)
    {
        return confirmed
            ? new AccountMessage(to, "Your Grimoire sign-in link", Body(
                to,
                "You can access your Grimoire account by visiting the URL below:",
                url,
                "If you didn't request this email, please ignore this."), sentAt)
            : new AccountMessage(to, "Confirm your Grimoire account", Body(
                to,
                "Your Grimoire account is ready. Confirm it by visiting the URL below:",
                url,
                "If you didn't create an account with us, please ignore this."), sentAt);
    }

    /// <summary>The email-change link, sent to the proposed address.</summary>
    public static AccountMessage EmailChange(string to, string url, DateTimeOffset sentAt)
    {
        return new AccountMessage(to, "Update email instructions", Body(
            to,
            "You can change your email by visiting the URL below:",
            url,
            "If you didn't request this change, please ignore this."), sentAt);
    }

    /// <summary>
    /// The external-identity approval link, sent to the account's current email. It names
    /// the provider and says that approving attaches it and signs in.
    /// </summary>
    public static AccountMessage ExternalApproval(string to, string providerLabel, string url, DateTimeOffset sentAt)
    {
        return new AccountMessage(to, "Confirm external sign-in", $"""

            ==============================

            Hi {to},

            Someone tried to sign into Grimoire with {providerLabel} using your email address.

            If that was you, confirm the link by visiting the URL below:

            {url}

            This will attach {providerLabel} to your existing Grimoire account and sign you in.

            If you did not request this, you can ignore this email.

            ==============================

            """, sentAt);
    }

    private static string Body(string to, string lead, string url, string closing)
    {
        return $"""

            ==============================

            Hi {to},

            {lead}

            {url}

            {closing}

            ==============================

            """;
    }
}

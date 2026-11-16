using System.Net;
using System.Text;
using Grimoire.Server.Http;
using Microsoft.Net.Http.Headers;

namespace Grimoire.Server.Features.Accounts.Internal.Mail;

/// <summary>The JSON form of <c>GET /dev/mailbox</c>: every held message, oldest first.</summary>
internal sealed record DevelopmentMailboxMessages(IReadOnlyList<DevelopmentMailboxMessage> Messages);

internal sealed record DevelopmentMailboxMessage(string To, string Subject, string Text, DateTimeOffset SentAt);

/// <summary>
/// <c>GET /dev/mailbox</c>, mapped only when the Development preview is enabled. It
/// answers <c>Accept: application/json</c> with the message list and anything else with
/// a plain HTML page. It is outside the OpenAPI document and never cached.
/// </summary>
internal static class DevelopmentMailboxEndpoint
{
    public const string Path = "/dev/mailbox";

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints
            .MapGet(Path, Handle)
            .AllowAnonymous()
            .ExcludeFromDescription();
    }

    private static IResult Handle(HttpContext context, DevelopmentMailbox mailbox)
    {
        context.Response.Headers[HeaderNames.CacheControl] = TargetResponseSecurity.NoStore;
        context.Response.Headers[HeaderNames.ContentSecurityPolicy] = TargetResponseSecurity.FrameAncestorsNone;
        context.Response.Headers[HeaderNames.XContentTypeOptions] = TargetResponseSecurity.NoSniff;

        var messages = mailbox.Messages
            .Select(static message => new DevelopmentMailboxMessage(
                message.To,
                message.Subject,
                message.Text,
                message.SentAt))
            .ToArray();

        if (context.Request.GetTypedHeaders().Accept
            .Any(static accept => accept.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)))
        {
            return TypedResults.Json(new DevelopmentMailboxMessages(messages));
        }

        var html = new StringBuilder(
            "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Development mailbox</title></head><body><h1>Development mailbox</h1>");
        foreach (var message in messages.Reverse())
        {
            html.Append("<article><h2>")
                .Append(WebUtility.HtmlEncode(message.Subject))
                .Append("</h2><p>To ")
                .Append(WebUtility.HtmlEncode(message.To))
                .Append("</p><pre>")
                .Append(WebUtility.HtmlEncode(message.Text))
                .Append("</pre></article>");
        }

        html.Append("</body></html>");
        return TypedResults.Content(html.ToString(), "text/html; charset=utf-8");
    }
}

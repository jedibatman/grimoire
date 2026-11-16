using Microsoft.Net.Http.Headers;

namespace Grimoire.Server.Http;

/// <summary>
/// Framing, referrer, and caching headers (design Decision 5):
/// <list type="bullet">
/// <item>every <c>/app-api/account/**</c> response, gate <c>503</c>s, challenges, and
/// rate-limit refusals included, sends <c>Cache-Control: no-store</c> and
/// <c>Content-Security-Policy: frame-ancestors 'none'</c>, and
/// <c>X-Content-Type-Options: nosniff</c> (as <c>/dev/mailbox</c> does);</item>
/// <item>the HTML shell sends <c>frame-ancestors 'none'</c> and
/// <c>Referrer-Policy: no-referrer</c>, and <c>no-store</c> for a link-token path while
/// every other shell response keeps <c>no-cache</c> (see <see cref="TargetSpaHosting"/>).</item>
/// </list>
/// </summary>
internal static class TargetResponseSecurity
{
    public const string FrameAncestorsNone = "frame-ancestors 'none'";
    public const string NoReferrer = "no-referrer";
    public const string NoStore = "no-store";
    public const string NoSniff = "nosniff";

    private static readonly PathString AccountApi = new("/app-api/account");

    /// <summary>Add before every middleware that can answer an account request.</summary>
    public static IApplicationBuilder UseTargetResponseSecurity(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.Use(static (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments(AccountApi, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.OnStarting(static state =>
                {
                    var headers = ((HttpContext)state).Response.Headers;
                    headers[HeaderNames.CacheControl] = NoStore;
                    headers[HeaderNames.ContentSecurityPolicy] = FrameAncestorsNone;
                    headers[HeaderNames.XContentTypeOptions] = NoSniff;
                    return Task.CompletedTask;
                }, context);
            }

            return next(context);
        });
    }
}

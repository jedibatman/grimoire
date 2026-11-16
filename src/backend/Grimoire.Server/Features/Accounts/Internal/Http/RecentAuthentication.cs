using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Http;

namespace Grimoire.Server.Features.Accounts.Internal.Http;

/// <summary>The recency window an endpoint requires, readable by route-table tests.</summary>
internal sealed record RecentAuthenticationMetadata(TimeSpan Window);

/// <summary>
/// The server-side recent-authentication check (design Decisions 7 and 8): the settings
/// read and every settings mutation need an authentication no more than ten minutes
/// old, and password replacement one no more than 20 minutes old. The check reads the
/// session's original authentication time, which a reissue keeps. It runs after the
/// group's expected-user and antiforgery filters, and a stale session gets <c>403</c>
/// <c>reauthentication-required</c> with nothing changed.
/// </summary>
internal static class RecentAuthentication
{
    public static readonly TimeSpan PasswordWindow = TimeSpan.FromMinutes(20);

    public static TBuilder RequireRecentAuthentication<TBuilder>(this TBuilder builder, TimeSpan window)
        where TBuilder : IEndpointConventionBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.WithMetadata(new RecentAuthenticationMetadata(window));
        builder.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            var session = AccountSessionContext.Current(http);
            var now = http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
            if (session is null || now - session.AuthenticatedAt > window)
            {
                return ReauthenticationRequired();
            }

            return await next(context);
        });

        return builder;
    }

    public static IResult ReauthenticationRequired()
    {
        return TargetProblemResults.Problem(
            StatusCodes.Status403Forbidden,
            "Sign in again to continue.",
            ProblemTypes.ReauthenticationRequired,
            ProblemDetailsInstances.TargetApi);
    }
}

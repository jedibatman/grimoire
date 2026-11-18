using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace Grimoire.Server.Http;

/// <summary>
/// Serves the release Vue build from the web root. The layout comes from
/// <c>src/frontend/scripts/release.mjs</c>: the HTML shell sits at the web root and every
/// other emitted file sits beneath <c>/app-assets/</c>, with Vite's content-hashed bundles
/// in <c>/app-assets/assets/</c>.
/// </summary>
internal static partial class TargetSpaHosting
{
    public const string ShellFile = "index.html";

    public const string ImmutableCacheControl = "public, max-age=31536000, immutable";

    public const string RevalidateCacheControl = "no-cache";

    /// <summary>
    /// The shell's policy: no framing, and images only from the target itself, data URIs,
    /// and the two Scryfall image hosts. Card images stay optional remote links that never
    /// gate a read (design Decision 5).
    /// </summary>
    public const string ShellContentSecurityPolicy =
        TargetResponseSecurity.FrameAncestorsNone +
        "; img-src 'self' data: https://cards.scryfall.io https://svgs.scryfall.io";

    private const string NotFoundType =
        "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5";

    private const string LinkTokenRequestKey = "Grimoire.Spa.LinkTokenRequest";

    private static readonly PathString AssetRoot = new("/app-assets");

    private static readonly PathString FingerprintedAssetRoot = new("/app-assets/assets");

    /// <summary>
    /// Serves the shell for <c>/</c> and existing files from the web root, then answers any
    /// other <c>/app-assets/**</c> request with 404 so a missing bundle never receives the
    /// HTML shell from the SPA fallback.
    /// </summary>
    public static IApplicationBuilder UseTargetSpaStaticFiles(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // The default-files rewrite and the fallback both replace the request path with
        // the shell file, so the token-route decision is made on the requested path first.
        app.Use(static (context, next) =>
        {
            context.Items[LinkTokenRequestKey] = IsLinkTokenRequest(context);
            return next(context);
        });
        app.UseDefaultFiles();
        app.UseStaticFiles(CreateStaticFileOptions());
        app.Use(static (context, next) =>
            context.Request.Path.StartsWithSegments(AssetRoot, StringComparison.OrdinalIgnoreCase)
                ? TargetProblemResults.WriteAsync(context, new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Static asset not found",
                    Type = NotFoundType,
                    Instance = ProblemDetailsInstances.GenericRequest
                })
                : next(context));

        return app;
    }

    /// <summary>
    /// Maps the HTML shell as the lowest-priority fallback. Call after every API and health
    /// route so those keep precedence.
    /// </summary>
    public static IEndpointRouteBuilder MapTargetSpaFallback(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // The shell is public; the fallback policy would otherwise deny it.
        endpoints.MapFallbackToFile(ShellFile, CreateStaticFileOptions()).AllowAnonymous();

        return endpoints;
    }

    private static StaticFileOptions CreateStaticFileOptions()
    {
        return new StaticFileOptions { OnPrepareResponse = ApplyCacheHeaders };
    }

    private static void ApplyCacheHeaders(StaticFileResponseContext context)
    {
        var headers = context.Context.Response.Headers;
        if (IsShell(context))
        {
            // Link-token paths never enter the HTTP cache; every other shell response
            // keeps revalidation (design Decisions 5 and 21).
            headers[HeaderNames.CacheControl] = context.Context.Items[LinkTokenRequestKey] is true
                ? TargetResponseSecurity.NoStore
                : RevalidateCacheControl;
            headers[HeaderNames.ContentSecurityPolicy] = ShellContentSecurityPolicy;
            headers["Referrer-Policy"] = TargetResponseSecurity.NoReferrer;
            return;
        }

        headers[HeaderNames.CacheControl] =
            IsFingerprinted(context.Context.Request.Path, context.File.Name)
                ? ImmutableCacheControl
                : RevalidateCacheControl;
    }

    /// <summary>
    /// Checks both the raw request target and the server-decoded path. The browser router
    /// matches the raw path while the server rule decodes first, so a path that either
    /// reading names a token route gets <c>no-store</c>.
    /// </summary>
    internal static bool IsLinkTokenRequest(HttpContext context)
    {
        var rawTarget = context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        if (!string.IsNullOrEmpty(rawTarget) && rawTarget[0] == '/')
        {
            var end = rawTarget.IndexOfAny(['?', '#']);
            if (TargetReturnPaths.IsLinkTokenPath(end < 0 ? rawTarget : rawTarget[..end]))
            {
                return true;
            }
        }

        return TargetReturnPaths.IsLinkTokenPath(context.Request.Path.Value);
    }

    private static bool IsShell(StaticFileResponseContext context)
    {
        return string.Equals(context.File.Name, ShellFile, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(context.Context.Request.Path.Value, "/" + ShellFile, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Only Vite's content-hashed output may be cached forever: a file directly in
    /// <c>/app-assets/assets/</c> named <c>name-HASH.ext</c>. Anything else, such as the shell
    /// or a <c>public/</c> file that keeps its own name, revalidates on every use.
    /// </summary>
    private static bool IsFingerprinted(PathString requestPath, string fileName)
    {
        return requestPath.StartsWithSegments(
                FingerprintedAssetRoot,
                StringComparison.OrdinalIgnoreCase,
                out var remaining) &&
            string.Equals(remaining.Value, "/" + fileName, StringComparison.Ordinal) &&
            ContentHashedFileName().IsMatch(fileName);
    }

    // Vite's default `[name]-[hash].[ext]`: the hash is 8 base64url characters, which can
    // be any mix of letters, digits, `_`, and `-`. The name alone cannot tell a hash from a
    // word, so `src/frontend/scripts/release.mjs` refuses to stage any file in `assets/` that
    // Vite's manifest did not emit; only content-hashed output can reach this folder.
    [GeneratedRegex(
        @"^.+-[A-Za-z0-9_-]{8}\.[A-Za-z0-9]+$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ContentHashedFileName();
}

using System.Text.RegularExpressions;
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

    private const string NotFoundType =
        "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5";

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

        endpoints.MapFallbackToFile(ShellFile, CreateStaticFileOptions());

        return endpoints;
    }

    private static StaticFileOptions CreateStaticFileOptions()
    {
        return new StaticFileOptions { OnPrepareResponse = ApplyCacheHeaders };
    }

    private static void ApplyCacheHeaders(StaticFileResponseContext context)
    {
        context.Context.Response.Headers[HeaderNames.CacheControl] =
            IsFingerprinted(context.Context.Request.Path, context.File.Name)
                ? ImmutableCacheControl
                : RevalidateCacheControl;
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

    // Vite's default `[name]-[hash].[ext]`: the hash is 8 base64url characters. A final
    // segment of only lower-case letters, `_`, or `-` reads as an ordinary word (for example
    // `icon-variants.svg`) and is not trusted; a real hash that happens to look like that
    // only loses immutable caching. Only Vite's emitted chunks belong in `assets/`: do not
    // add a `public/assets/` folder, whose hand-named files could match this pattern.
    [GeneratedRegex(
        @"^.+-(?![a-z_-]{8}\.)[A-Za-z0-9_-]{8}\.[A-Za-z0-9]+$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ContentHashedFileName();
}

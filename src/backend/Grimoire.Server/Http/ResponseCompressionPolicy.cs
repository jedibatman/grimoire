using System.IO.Compression;
using Microsoft.AspNetCore.ResponseCompression;

namespace Grimoire.Server.Http;

/// <summary>
/// Compresses only the responses that are expensive over the wire: Vite's hashed bundles and
/// the four largest data reads. Brotli is offered first and gzip second, both at
/// <see cref="CompressionLevel.Fastest"/>; the compressible types and the header handling are
/// the framework defaults. Every other path, every account, sign-in, and provider route
/// included, never reaches the middleware, so it is always sent plain. A route whose responses
/// carry a credential must never be added to the list.
/// </summary>
internal static class ResponseCompressionPolicy
{
    private static readonly PathString[] ListedPrefixes =
    [
        new("/app-assets/assets"),
        new("/app-api/collection/cards"),
        new("/app-api/decks"),
        new("/app-api/catalog/mtg/cards"),
        new("/app-api/playtests/sessions")
    ];

    /// <summary>
    /// Whether the decoded request path starts, by whole segment and ignoring case, with a
    /// listed prefix.
    /// </summary>
    public static bool IsListed(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var path = context.Request.Path;
        foreach (var prefix in ListedPrefixes)
        {
            if (path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static IServiceCollection AddListedResponseCompression(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddResponseCompression(static options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
        });
        services.Configure<BrotliCompressionProviderOptions>(static options => options.Level = CompressionLevel.Fastest);
        services.Configure<GzipCompressionProviderOptions>(static options => options.Level = CompressionLevel.Fastest);

        return services;
    }

    /// <summary>Add right after the exception handler and before the static files.</summary>
    public static IApplicationBuilder UseListedResponseCompression(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.UseWhen(IsListed, static branch => branch.UseResponseCompression());
    }
}

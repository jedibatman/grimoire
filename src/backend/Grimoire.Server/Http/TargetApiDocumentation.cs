using System.Collections.Frozen;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Swashbuckle.AspNetCore.SwaggerUI;

namespace Grimoire.Server.Http;

/// <summary>
/// The interactive documentation page at <c>/api/docs</c> (design Decision 8): the pinned
/// Swagger UI middleware renders the committed public document from <c>/api/openapi</c>
/// and authorizes through the registered documentation client with S256 PKCE and no
/// secret. Every route here is anonymous and in neither OpenAPI document:
/// <list type="bullet">
/// <item><c>/api/docs/{**path}</c>: the middleware, which redirects <c>/api/docs</c> to
/// <c>/api/docs/index.html</c> and serves an exact allowlist of its embedded static files.
/// It outranks the <c>/api/{**path}</c> fallback, and every other path is a Problem
/// Details <c>404</c>.</item>
/// <item><c>/api/docs/oauth2-redirect</c>: the registered, extensionless callback, a
/// target-owned page that first loads the guard script.</item>
/// <item><c>/api/docs/oauth2-redirect-guard.js</c>: the guard, which loads the pinned
/// <c>oauth2-redirect.js</c> only for a same-origin opener that is waiting for a Swagger UI
/// authorization. Otherwise the page keeps its static instruction and posts nothing.</item>
/// </list>
/// Every response carries the documentation CSP, <c>Referrer-Policy: no-referrer</c>, and
/// <c>Cache-Control: no-cache</c>, and no <c>Cross-Origin-Opener-Policy</c>, which would
/// sever the popup's opener.
/// </summary>
internal static class TargetApiDocumentation
{
    public const string PagePath = "/api/docs";
    public const string IndexPath = "/api/docs/index.html";
    public const string CallbackPath = "/api/docs/oauth2-redirect";
    public const string GuardScriptPath = "/api/docs/oauth2-redirect-guard.js";

    /// <summary>The registered documentation client (<c>Identity:Clients</c>).</summary>
    public const string ClientId = "11111111-1111-1111-1111-111111111111";

    /// <summary>Swagger UI keeps no inline script; its configuration is the same-origin <c>index.js</c>.</summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
        "connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";

    public const string CacheControl = "no-cache";

    /// <summary>The static instruction the callback shows when no documentation page opened it.</summary>
    public const string CallbackInstruction =
        "This window finishes authorization for the Grimoire API documentation page and has nothing to show on its own.";

    private const string RoutePrefix = "api/docs";
    private const string IssuerKey = "Identity:Issuer";
    private const string SignInPath = "/users/log-in";

    /// <summary>
    /// The exact paths the Swagger UI middleware may answer: the page and its trailing-slash
    /// form (both redirect to the index), the index and its configuration, and the pinned
    /// static files the index loads. Matching is ordinal on the decoded path, so the pinned
    /// unguarded <c>oauth2-redirect.html</c>, its embedded-provider aliases such as
    /// <c>oauth2-redirect/html</c>, and every other embedded file are Problem Details
    /// <c>404</c>s. The target-owned callback and guard are separate literal endpoints.
    /// </summary>
    private static readonly FrozenSet<string> ServedPaths = FrozenSet.Create(
        StringComparer.Ordinal,
        PagePath,
        PagePath + "/",
        IndexPath,
        PagePath + "/index.js",
        PagePath + "/index.css",
        PagePath + "/swagger-ui.css",
        PagePath + "/swagger-ui-bundle.js",
        PagePath + "/swagger-ui-standalone-preset.js",
        PagePath + "/oauth2-redirect.js",
        PagePath + "/favicon-16x16.png",
        PagePath + "/favicon-32x32.png");

    private const string NotFoundType = "https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5";

    /// <summary>
    /// The pinned Swagger UI index with the <c>%(HeadContent)</c> slot removed and a static
    /// sign-in notice added: a mailed sign-in link opens in another tab, so the reader
    /// signs in first and then authorizes.
    /// </summary>
    private const string IndexTemplate = $$"""
        <!doctype html>
        <html lang="en">
        <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>%(DocumentTitle)</title>
            <link rel="stylesheet" type="text/css" href="%(StylesPath)">
            <link rel="stylesheet" type="text/css" href="./index.css">
            <link rel="icon" type="image/png" href="./favicon-32x32.png" sizes="32x32">
            <link rel="icon" type="image/png" href="./favicon-16x16.png" sizes="16x16">
        </head>
        <body>
            <header id="grimoire-docs-sign-in" style="font-family: sans-serif; padding: 12px 20px; border-bottom: 1px solid #d0d0d0; background: #ffffff; color: #1f1f1f;">
                <p style="margin: 0;"><a href="{{SignInPath}}" style="color: #1a4fa0;">Sign in to Grimoire</a> in this browser first, then return here and choose Authorize. A sign-in link sent by email opens in another tab and cannot finish authorizing this page.</p>
            </header>
            <div id="swagger-ui"></div>
            <script src="%(ScriptBundlePath)" charset="utf-8"></script>
            <script src="%(ScriptPresetsPath)" charset="utf-8"></script>
            <script src="index.js" charset="utf-8"></script>
        </body>
        </html>

        """;

    private const string CallbackPage = $$"""
        <!doctype html>
        <html lang="en">
        <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>Grimoire API documentation</title>
            <script src="{{GuardScriptPath}}"></script>
        </head>
        <body>
            <main>
                <h1>Grimoire API documentation</h1>
                <p id="docs-callback-message">{{CallbackInstruction}} Return to the <a href="{{IndexPath}}">API documentation page</a>.</p>
            </main>
        </body>
        </html>

        """;

    /// <summary>
    /// Delegates to the pinned <c>oauth2-redirect.js</c> only when the opener is a
    /// same-origin window waiting for a Swagger UI authorization. Reading a cross-origin
    /// opener throws, which the <c>catch</c> turns into "do nothing".
    /// </summary>
    private const string GuardScript = """
        'use strict';
        (function () {
          var waiting = false;
          try {
            var opener = window.opener;
            waiting = Boolean(opener) &&
              opener !== window &&
              opener.location.origin === window.location.origin &&
              typeof opener.swaggerUIRedirectOauth2 === 'object' &&
              opener.swaggerUIRedirectOauth2 !== null;
          } catch (error) {
            waiting = false;
          }

          if (!waiting) {
            return;
          }

          var script = document.createElement('script');
          script.src = '/api/docs/oauth2-redirect.js';
          document.head.appendChild(script);
        })();

        """;

    public static IEndpointRouteBuilder MapTargetApiDocumentation(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var configuration = endpoints.ServiceProvider.GetRequiredService<IConfiguration>();
        var options = CreateOptions(configuration[IssuerKey]);

        var documentation = endpoints.CreateApplicationBuilder();
        documentation.Use(static (context, next) =>
            context.Request.Path.Value is { } path && ServedPaths.Contains(path)
                ? next(context)
                : WriteNotFoundAsync(context));
        documentation.UseSwaggerUI(options);
        documentation.Run(WriteNotFoundAsync);
        var pipeline = documentation.Build();

        string[] methods = [HttpMethods.Get, HttpMethods.Head];

        endpoints
            .MapMethods(PagePath + "/{**path}", methods, context =>
            {
                ApplyHeaders(context);
                return pipeline(context);
            })
            .AllowAnonymous()
            .ExcludeFromDescription();

        endpoints
            .MapMethods(CallbackPath, methods, static context =>
            {
                ApplyHeaders(context);
                return Results.Content(CallbackPage, "text/html; charset=utf-8", Encoding.UTF8).ExecuteAsync(context);
            })
            .AllowAnonymous()
            .ExcludeFromDescription();

        endpoints
            .MapMethods(GuardScriptPath, methods, static context =>
            {
                ApplyHeaders(context);
                return Results.Content(GuardScript, "text/javascript; charset=utf-8", Encoding.UTF8).ExecuteAsync(context);
            })
            .AllowAnonymous()
            .ExcludeFromDescription();

        return endpoints;
    }

    /// <summary>The Swagger UI configuration: Phoenix's page settings plus the target's storage and URL rules.</summary>
    internal static SwaggerUIOptions CreateOptions(string? issuer)
    {
        if (!Uri.TryCreate(issuer, UriKind.Absolute, out var issuerUri))
        {
            throw new InvalidOperationException("Identity:Issuer must be an absolute origin for the API documentation callback.");
        }

        var options = new SwaggerUIOptions
        {
            RoutePrefix = RoutePrefix,
            DocumentTitle = "Grimoire API documentation",
            IndexStream = static () => new MemoryStream(Encoding.UTF8.GetBytes(IndexTemplate)),
            HeadContent = string.Empty,
            ExposeSwaggerDocumentUrlsRoute = false,
            CacheLifetime = null
        };

        options.ConfigObject.Urls = [new UrlDescriptor { Name = "Grimoire API", Url = PublicOpenApiDocumentEndpoint.Path }];
        options.ConfigObject.OAuth2RedirectUrl = new Uri(issuerUri, CallbackPath).AbsoluteUri;
        options.ConfigObject.DisplayOperationId = true;
        options.ConfigObject.DefaultModelsExpandDepth = -1;

        // Nothing reaches browser storage or the URL hash.
        options.ConfigObject.PersistAuthorization = false;
        options.ConfigObject.DeepLinking = false;
        options.ConfigObject.ValidatorUrl = null;

        options.OAuthConfigObject.ClientId = ClientId;
        options.OAuthConfigObject.ClientSecret = null;
        options.OAuthConfigObject.UsePkceWithAuthorizationCodeGrant = true;
        options.OAuthConfigObject.UseBasicAuthenticationWithAccessCodeGrant = false;

        return options;
    }

    private static void ApplyHeaders(HttpContext context)
    {
        context.Response.OnStarting(static state =>
        {
            var headers = ((HttpContext)state).Response.Headers;
            headers[HeaderNames.ContentSecurityPolicy] = ContentSecurityPolicy;
            headers["Referrer-Policy"] = TargetResponseSecurity.NoReferrer;
            headers[HeaderNames.CacheControl] = CacheControl;
            headers[HeaderNames.XContentTypeOptions] = TargetResponseSecurity.NoSniff;
            return Task.CompletedTask;
        }, context);
    }

    private static Task WriteNotFoundAsync(HttpContext context)
    {
        return TargetProblemResults.WriteAsync(context, new ProblemDetails
        {
            Status = StatusCodes.Status404NotFound,
            Title = "Documentation file not found",
            Type = NotFoundType,
            Instance = ProblemDetailsInstances.TargetApi
        });
    }
}

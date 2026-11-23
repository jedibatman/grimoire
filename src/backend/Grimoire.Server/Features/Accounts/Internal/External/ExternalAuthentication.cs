using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Grimoire.Server.Features.Accounts.Internal.External;

/// <summary>
/// Upstream OpenID Connect through the ASP.NET Core handler (design Decision 9). Every
/// configured provider becomes one scheme, named by <see cref="SchemeFor"/>, configured
/// from <c>Identity:ExternalProviders</c> when the scheme provider is first built:
/// <list type="bullet">
/// <item>authorization code with PKCE, state, nonce, and the correlation cookie;
/// <c>response_mode=query</c>, never the handler's <c>form_post</c> default;</item>
/// <item>callbacks at <c>/auth/{slug}/callback</c>, with the redirect URI built from
/// <c>Identity:Issuer</c>, never the request <c>Host</c>;</item>
/// <item>correlation and nonce cookies <c>SameSite=Lax</c> with the same-as-request
/// <c>Secure</c> policy, so the top-level GET callback works on plain-HTTP localhost;</item>
/// <item>metadata over HTTPS, except for a loopback authority;</item>
/// <item>upstream tokens discarded (<c>SaveTokens=false</c>); the validated ID-token
/// issuer, subject, and claims plus the UserInfo claims go to the
/// <see cref="ExternalTicketHandler"/>, never into a Grimoire credential.</item>
/// </list>
/// </summary>
internal static class ExternalAuthentication
{
    public const string SchemePrefix = "GrimoireOidc.";
    public const string CorrelationCookiePrefix = "grimoire_external_correlation.";
    public const string NonceCookiePrefix = "grimoire_external_nonce.";

    /// <summary>
    /// The category the OpenID Connect handler logs under. Its errors carry exception text
    /// from the upstream exchange, so it logs nothing; Accounts records each outcome with
    /// a fixed event instead (design Decision 17).
    /// </summary>
    public const string HandlerLogCategory = "Microsoft.AspNetCore.Authentication.OpenIdConnect";

    public static string SchemeFor(string slug) => SchemePrefix + slug;

    public static string CallbackPath(string slug) => $"/auth/{slug}/callback";

    public static string CompletePath(string slug) => $"/auth/{slug}/complete";

    public static IServiceCollection AddExternalAuthentication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, ExternalTicketHandler>(ExternalTicketHandler.SchemeName, configureOptions: null);

        services.AddSingleton<ExternalTicketStore>();
        services.AddSingleton<ExternalStateLedger>();
        services.AddSingleton<ExternalTicketCookie>();
        services.AddSingleton<ExternalProviderCatalog>();
        services.AddScoped<ExternalOidcEvents>();

        // Schemes and their options come from the bound Identity section, so a provider
        // added by any configuration source (a test host's included) is registered.
        services.AddSingleton<IConfigureOptions<AuthenticationOptions>, ExternalSchemeRegistration>();
        services.AddSingleton<IConfigureOptions<OpenIdConnectOptions>, ExternalOidcOptionsSetup>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IPostConfigureOptions<OpenIdConnectOptions>, OpenIdConnectPostConfigureOptions>());
        services.AddSingleton<IPostConfigureOptions<OpenIdConnectOptions>, ExternalOidcOptionsValidation>();

        services.Configure<LoggerFilterOptions>(static options =>
            options.AddFilter(HandlerLogCategory, LogLevel.None));

        return services;
    }

    private sealed class ExternalSchemeRegistration(IOptions<AccountsOptions> accounts) : IConfigureOptions<AuthenticationOptions>
    {
        public void Configure(AuthenticationOptions options)
        {
            foreach (var slug in accounts.Value.ExternalProviders.Keys.Where(ExternalProviderRules.IsSlug).Order(StringComparer.Ordinal))
            {
                options.AddScheme(SchemeFor(slug), scheme => scheme.HandlerType = typeof(OpenIdConnectHandler));
            }
        }
    }

    private sealed class ExternalOidcOptionsSetup(IOptions<AccountsOptions> accounts) : IConfigureNamedOptions<OpenIdConnectOptions>
    {
        public void Configure(OpenIdConnectOptions options)
        {
        }

        public void Configure(string? name, OpenIdConnectOptions options)
        {
            if (name is null || !name.StartsWith(SchemePrefix, StringComparison.Ordinal))
            {
                return;
            }

            var slug = name[SchemePrefix.Length..];
            var accountOptions = accounts.Value;
            if (!accountOptions.ExternalProviders.TryGetValue(slug, out var provider) || provider is null)
            {
                return;
            }

            var method = ExternalClientAuthentication.Resolve(provider);
            options.Authority = provider.Authority;
            options.ClientId = provider.ClientId;

            // The handler redeems the code and validates the token response itself for
            // every method. It always puts a secret in the form body, so for
            // client_secret_basic the backchannel moves it into the Authorization header.
            options.ClientSecret = method == ExternalClientAuthentication.None ? null : provider.ClientSecret;
            if (method == ExternalClientAuthentication.Basic)
            {
                options.BackchannelHttpHandler = new ClientSecretBasicHandler(provider.ClientId, provider.ClientSecret!)
                {
                    InnerHandler = new HttpClientHandler()
                };
            }

            options.RequireHttpsMetadata = !ExternalProviderRules.HasLoopbackAuthority(provider);

            options.ResponseType = OpenIdConnectResponseType.Code;
            options.ResponseMode = OpenIdConnectResponseMode.Query;
            options.UsePkce = true;
            options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
            options.Scope.Clear();
            foreach (var scope in ExternalProviderRules.Scopes(provider))
            {
                options.Scope.Add(scope);
            }

            options.CallbackPath = CallbackPath(slug);

            // Upstream-initiated sign-out is not supported: with no paths, the handler
            // claims no sign-out request and the /auth redacted 404 answers.
            options.SignedOutCallbackPath = PathString.Empty;
            options.RemoteSignOutPath = PathString.Empty;
            options.SignInScheme = ExternalTicketHandler.SchemeName;
            options.SignOutScheme = ExternalTicketHandler.SchemeName;

            options.SaveTokens = false;
            options.GetClaimsFromUserInfoEndpoint = true;
            options.MapInboundClaims = false;
            options.UseTokenLifetime = false;
            options.DisableTelemetry = true;
            options.SkipUnrecognizedRequests = false;
            // The handler validates state itself: it must unprotect to this scheme's
            // properties and match the correlation cookie. The protocol validator's own
            // state check stays at the handler default (off), because the handler never
            // gives it the state.
            options.ProtocolValidator.RequireNonce = true;
            options.BackchannelTimeout = TimeSpan.FromSeconds(15);
            options.RemoteAuthenticationTimeout = ExternalStateLedger.Lifetime;

            ConfigureCookie(options.CorrelationCookie, CorrelationCookiePrefix);
            ConfigureCookie(options.NonceCookie, NonceCookiePrefix);

            options.EventsType = typeof(ExternalOidcEvents);
        }

        private static void ConfigureCookie(CookieBuilder cookie, string name)
        {
            cookie.Name = name;
            cookie.HttpOnly = true;
            cookie.SameSite = SameSiteMode.Lax;
            cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            cookie.IsEssential = true;
        }
    }

    /// <summary>
    /// After the handler's own post-configure: binds each scheme's discovery to its
    /// configured authority, then runs the handler's option checks.
    /// </summary>
    private sealed class ExternalOidcOptionsValidation(ILoggerFactory loggers) : IPostConfigureOptions<OpenIdConnectOptions>
    {
        public void PostConfigure(string? name, OpenIdConnectOptions options)
        {
            if (name is null || !name.StartsWith(SchemePrefix, StringComparison.Ordinal))
            {
                return;
            }

            if (options.Authority is { Length: > 0 } authority && options.MetadataAddress is { Length: > 0 } metadata)
            {
                options.ConfigurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                    metadata,
                    new IssuerBoundConfigurationRetriever(
                        name[SchemePrefix.Length..],
                        authority,
                        loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory)),
                    new HttpDocumentRetriever(options.Backchannel) { RequireHttps = options.RequireHttpsMetadata })
                {
                    RefreshInterval = options.RefreshInterval,
                    AutomaticRefreshInterval = options.AutomaticRefreshInterval
                };
            }

            options.Validate(name);
        }
    }
}

/// <summary>
/// Reads a provider's discovery document and accepts it only when its <c>issuer</c> is
/// the configured authority (OpenID Connect Discovery 1.0 section 4.3; a trailing slash
/// may differ). The handler validates every ID token against the issuer accepted here,
/// so a provider cannot claim another provider's issuer, or Grimoire's.
/// </summary>
internal sealed class IssuerBoundConfigurationRetriever(string slug, string authority, ILogger events)
    : IConfigurationRetriever<OpenIdConnectConfiguration>
{
    public async Task<OpenIdConnectConfiguration> GetConfigurationAsync(
        string address,
        IDocumentRetriever retriever,
        CancellationToken cancel)
    {
        var configuration = await OpenIdConnectConfigurationRetriever.GetAsync(address, retriever, cancel);
        if (!IsAuthority(configuration.Issuer, authority))
        {
            TargetDiagnosticEvents.ExternalCallbackFailed(events, slug, "issuer_mismatch");
            throw new InvalidOperationException("The provider's discovery issuer is not its configured authority.");
        }

        return configuration;
    }

    public static bool IsAuthority(string? issuer, string authority)
    {
        return !string.IsNullOrEmpty(issuer) &&
               string.Equals(issuer.TrimEnd('/'), authority.TrimEnd('/'), StringComparison.Ordinal);
    }
}

/// <summary>
/// <c>client_secret_basic</c> for the handler's code redemption (RFC 6749 section 2.3.1):
/// moves <c>client_secret</c> out of a token request's form body into the
/// <c>Authorization: Basic</c> header, each part form-encoded before the base64 encoding.
/// Any other backchannel request (discovery, keys, UserInfo) passes unchanged.
/// </summary>
internal sealed class ClientSecretBasicHandler(string clientId, string clientSecret) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Method == HttpMethod.Post &&
            request.Content is { } content &&
            content.Headers.ContentType?.MediaType == "application/x-www-form-urlencoded")
        {
            var fields = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(
                await content.ReadAsStringAsync(cancellationToken));
            if (fields.ContainsKey(OpenIdConnectParameterNames.ClientSecret))
            {
                request.Content = new FormUrlEncodedContent(
                    fields
                        .Where(static field => field.Key != OpenIdConnectParameterNames.ClientSecret)
                        .SelectMany(static field => field.Value.Select(value => KeyValuePair.Create(field.Key, value ?? string.Empty))));
                content.Dispose();

                var credentials = $"{WebUtility.UrlEncode(clientId)}:{WebUtility.UrlEncode(clientSecret)}";
                request.Headers.Authorization = new AuthenticationHeaderValue(
                    "Basic",
                    Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials)));
            }
        }

        return await base.SendAsync(request, cancellationToken);
    }
}

/// <summary>The configured providers, by slug and label only (design Decision 9).</summary>
internal sealed class ExternalProviderCatalog(IOptionsMonitor<AccountsOptions> options)
{
    /// <summary>Every configured provider, ordered by slug.</summary>
    public IReadOnlyList<(string Slug, string Label)> All()
    {
        return
        [
            .. options.CurrentValue.ExternalProviders
                .Where(static entry => ExternalProviderRules.IsSlug(entry.Key) && entry.Value is not null)
                .OrderBy(static entry => entry.Key, StringComparer.Ordinal)
                .Select(static entry => (entry.Key, entry.Value.Label))
        ];
    }

    /// <summary>The label of a configured provider, or <c>null</c> when <paramref name="slug"/> is not one.</summary>
    public string? LabelOf(string? slug)
    {
        return slug is not null &&
               ExternalProviderRules.IsSlug(slug) &&
               options.CurrentValue.ExternalProviders.TryGetValue(slug, out var provider) &&
               provider is not null
            ? provider.Label
            : null;
    }

    public bool IsConfigured(string? slug) => LabelOf(slug) is not null;
}

/// <summary>
/// The handler events of every external scheme:
/// <list type="bullet">
/// <item>the redirect URI uses the <c>Identity:Issuer</c> origin;</item>
/// <item>a validated ID token must carry the discovery issuer (which is the configured
/// authority) and a non-empty subject that fit the identity columns; its issuer, subject,
/// and claims become protected items, and UserInfo claims are merged into the claims, its
/// email only together with its own <c>email_verified</c>;</item>
/// <item>the validated callback is stored for <c>/auth/{slug}/complete</c>;</item>
/// <item>any remote failure returns to a safe local page with a fixed <c>reason</c> and
/// records a fixed event, never the exception.</item>
/// </list>
/// </summary>
internal sealed class ExternalOidcEvents(
    IOptionsMonitor<AccountsOptions> accounts,
    ExternalTicketCookie tickets,
    ExternalStateLedger states,
    ILoggerFactory loggers) : OpenIdConnectEvents
{
    /// <summary>The identity columns are <c>varchar(255)</c>.</summary>
    public const int MaxColumnLength = 255;

    /// <summary>
    /// The largest serialized claims document an external identity stores, in UTF-8
    /// bytes. A callback over it is refused before the claims are held anywhere.
    /// </summary>
    public const int MaxClaimsBytes = 16 * 1024;

    public static bool IsWithinClaimsCap(string claimsJson) => Encoding.UTF8.GetByteCount(claimsJson) <= MaxClaimsBytes;

    /// <summary>The request item naming the ceremony whose ledger entry this callback consumed.</summary>
    private static readonly object ConsumedCeremonyKey = new();

    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory);

    public override Task RedirectToIdentityProvider(RedirectContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.ProtocolMessage.RedirectUri =
            accounts.CurrentValue.IssuerOrigin + context.Options.CallbackPath.Value;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Only a query-mode authorization-code response may continue: a GET carrying a
    /// <c>code</c> or a provider <c>error</c>, and no token. The handler would otherwise
    /// accept a form post or an implicit-flow <c>id_token</c>, which skips the token
    /// endpoint (PKCE, client authentication, UserInfo) and the single-use state check.
    /// </summary>
    public override Task MessageReceived(MessageReceivedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var message = context.ProtocolMessage;
        if (!HttpMethods.IsGet(context.Request.Method) ||
            !string.IsNullOrEmpty(message.IdToken) ||
            !string.IsNullOrEmpty(message.AccessToken) ||
            (string.IsNullOrEmpty(message.Code) && string.IsNullOrEmpty(message.Error)))
        {
            Refuse(context, "response_invalid");
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// The handler has matched the state to this browser's correlation cookie; before the
    /// code is redeemed, the state must not have been used before.
    /// </summary>
    public override Task AuthorizationCodeReceived(AuthorizationCodeReceivedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var items = context.Properties?.Items;
        string? Item(string name) => items?.TryGetValue(name, out var value) == true ? value : null;

        var ceremonyId = Item(ExternalItems.CeremonyId);
        switch (states.Use(ceremonyId, Item(ExternalItems.StartedAt)))
        {
            case ExternalStateUse.First:
                // The ticket is accepted only for the ceremony this request consumed.
                context.HttpContext.Items[ConsumedCeremonyKey] = ceremonyId;
                break;
            case ExternalStateUse.Replayed:
                Refuse(context, "state_replayed");
                break;
            case ExternalStateUse.Expired:
                Refuse(context, "state_expired");
                break;
            case ExternalStateUse.Full:
                RefuseUnavailable(context, context.Properties, "state_store_full");
                break;
        }

        return Task.CompletedTask;
    }

    public override async Task TokenValidated(TokenValidatedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var token = context.SecurityToken;
        var configuration = await context.Options.ConfigurationManager!.GetConfigurationAsync(context.HttpContext.RequestAborted);
        var issuer = token?.Issuer;
        var subject = token?.Subject;

        // The configuration manager accepted only a discovery issuer equal to the
        // configured authority; the token must carry that same issuer.
        if (token is null ||
            string.IsNullOrEmpty(issuer) ||
            !string.Equals(issuer, configuration.Issuer, StringComparison.Ordinal) ||
            !IssuerBoundConfigurationRetriever.IsAuthority(issuer, context.Options.Authority ?? string.Empty) ||
            issuer.Length > MaxColumnLength ||
            string.IsNullOrWhiteSpace(subject) ||
            subject.Length > MaxColumnLength ||
            context.Properties is null)
        {
            Refuse(context); // The ID token did not identify an upstream account.
            return;
        }

        JsonObject claims;
        try
        {
            claims = JsonNode.Parse(Base64UrlEncoder.Decode(token.RawPayload)) as JsonObject
                ?? throw new JsonException("The ID token payload is not an object.");
        }
        catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException)
        {
            Refuse(context); // The ID token payload could not be read.
            return;
        }

        var claimsJson = claims.ToJsonString();
        if (!IsWithinClaimsCap(claimsJson))
        {
            Refuse(context, "claims_too_large");
            return;
        }

        context.Properties.Items[ExternalItems.Issuer] = issuer;
        context.Properties.Items[ExternalItems.Subject] = subject;
        context.Properties.Items[ExternalItems.Claims] = claimsJson;
    }

    public override Task UserInformationReceived(UserInformationReceivedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // The handler has already required the UserInfo subject to equal the ID token's.
        if (context.Properties?.Items.TryGetValue(ExternalItems.Claims, out var stored) != true ||
            JsonNode.Parse(stored!) is not JsonObject claims ||
            JsonNode.Parse(context.User.RootElement.GetRawText()) is not JsonObject userInfo)
        {
            Refuse(context); // The UserInfo response could not be read.
            return Task.CompletedTask;
        }

        // The email and its verification flag are one fact: UserInfo replaces the ID
        // token's pair only when it reports both members.
        var replacesEmail = userInfo.ContainsKey("email") && userInfo.ContainsKey("email_verified");
        foreach (var (name, value) in userInfo.ToArray())
        {
            // The validated ID token keeps the identity-bearing members.
            if (name is "iss" or "sub" or "aud" || (name is "email" or "email_verified" && !replacesEmail))
            {
                continue;
            }

            userInfo.Remove(name);
            claims[name] = value;
        }

        var claimsJson = claims.ToJsonString();
        if (!IsWithinClaimsCap(claimsJson))
        {
            Refuse(context, "claims_too_large");
            return Task.CompletedTask;
        }

        context.Properties.Items[ExternalItems.Claims] = claimsJson;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Stores the validated callback for <c>/auth/{slug}/complete</c> and sends the browser
    /// there. A full store fails closed to the unavailable page; nothing is signed in.
    /// </summary>
    public override Task TicketReceived(TicketReceivedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Backstop: this request must itself have consumed the ceremony's ledger entry,
        // which happens only on the authorization-code path.
        var ceremonyId = context.Properties?.Items.TryGetValue(ExternalItems.CeremonyId, out var id) == true ? id : null;
        if (string.IsNullOrEmpty(ceremonyId) ||
            context.HttpContext.Items[ConsumedCeremonyKey] is not string consumed ||
            !string.Equals(consumed, ceremonyId, StringComparison.Ordinal))
        {
            Refuse(context, "state_unconsumed");
            return Task.CompletedTask;
        }

        var completion = ExternalCompletion.From(context.Properties);
        if (completion is null)
        {
            Refuse(context, "ticket_invalid");
            return Task.CompletedTask;
        }

        // Already checked when the claims were read; never held in a completion over the cap.
        if (!IsWithinClaimsCap(completion.ClaimsJson))
        {
            Refuse(context, "claims_too_large");
            return Task.CompletedTask;
        }

        if (!tickets.Write(context.HttpContext, completion))
        {
            RefuseUnavailable(context, context.Properties, "ticket_store_full");
            return Task.CompletedTask;
        }

        context.Response.Redirect(ExternalAuthentication.CompletePath(completion.Slug));
        context.HandleResponse();
        return Task.CompletedTask;
    }

    public override Task RemoteFailure(RemoteFailureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Refuse(context);
        return Task.CompletedTask;
    }

    public override Task AccessDenied(AccessDeniedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Refuse(context);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Ends a failed callback on its fixed page and records the fixed event, never the
    /// failure. The events refuse through here rather than <c>Fail</c>, because a failure
    /// raised from an event reaches <see cref="RemoteFailure"/> without the properties
    /// that say whether the ceremony was a link.
    /// </summary>
    private void Refuse<TOptions>(HandleRequestContext<TOptions> context, string reason = "failed")
        where TOptions : AuthenticationSchemeOptions
    {
        var properties = context switch
        {
            RemoteFailureContext failure => failure.Properties,
            AccessDeniedContext denied => denied.Properties,
            TicketReceivedContext ticket => ticket.Properties,
            RemoteAuthenticationContext<OpenIdConnectOptions> remote => remote.Properties,
            _ => null
        };
        TargetDiagnosticEvents.ExternalCallbackFailed(_events, SlugOf(context.Scheme.Name) ?? "unknown", reason);
        var link = properties?.Items.TryGetValue(ExternalItems.Intent, out var intent) == true &&
                   intent == ExternalIntents.Link;
        context.Response.Redirect(link
            ? ExternalRedirects.LinkFailed
            : ExternalRedirects.ForSignIn(ExternalRedirects.SignInFailed, ReturnPathOf(properties)));
        context.HandleResponse();
    }

    /// <summary>A full in-memory store fails closed: the unavailable page (or link-failed), with a fixed event.</summary>
    private void RefuseUnavailable<TOptions>(
        HandleRequestContext<TOptions> context,
        AuthenticationProperties? properties,
        string reason)
        where TOptions : AuthenticationSchemeOptions
    {
        TargetDiagnosticEvents.ExternalCallbackFailed(_events, SlugOf(context.Scheme.Name) ?? "unknown", reason);
        var link = properties?.Items.TryGetValue(ExternalItems.Intent, out var intent) == true &&
                   intent == ExternalIntents.Link;
        context.Response.Redirect(link
            ? ExternalRedirects.LinkFailed
            : ExternalRedirects.ForSignIn(ExternalRedirects.ProviderUnavailable, ReturnPathOf(properties)));
        context.HandleResponse();
    }

    /// <summary>The start's return path, already sanitized there, or null when the state was unreadable.</summary>
    private static string? ReturnPathOf(AuthenticationProperties? properties)
    {
        return properties?.Items.TryGetValue(ExternalItems.ReturnPath, out var returnPath) == true
            ? TargetReturnPaths.Sanitize(returnPath)
            : null;
    }

    private static string? SlugOf(string scheme)
    {
        return scheme.StartsWith(ExternalAuthentication.SchemePrefix, StringComparison.Ordinal)
            ? scheme[ExternalAuthentication.SchemePrefix.Length..]
            : null;
    }
}

/// <summary>
/// The local pages an external ceremony ends on, each with a fixed <c>reason</c> the
/// browser maps to a message. No upstream value ever reaches one of these URLs.
/// </summary>
internal static class ExternalRedirects
{
    public const string SignInPath = "/users/log-in";
    public const string SettingsPath = "/users/settings";

    public const string SignInFailed = SignInPath + "?reason=external-failed";
    public const string ProviderUnavailable = SignInPath + "?reason=external-unavailable";
    public const string ApprovalSent = SignInPath + "?reason=external-approval-sent";
    public const string EmailMissing = SignInPath + "?reason=external-email-missing";
    public const string EmailUnverified = SignInPath + "?reason=external-email-unverified";

    public const string Linked = SettingsPath + "?reason=external-linked";
    public const string AlreadyLinked = SettingsPath + "?reason=external-already-linked";
    public const string IdentityTaken = SettingsPath + "?reason=external-identity-taken";
    public const string LinkFailed = SettingsPath + "?reason=external-link-failed";

    // Refused starts (a top-level form post cannot show a Problem Details body).
    public const string SignInRateLimited = SignInPath + "?reason=external-rate-limited";
    public const string LinkRateLimited = SettingsPath + "?reason=external-rate-limited";

    /// <summary>A link start with no session: sign in, then return to settings.</summary>
    public const string LinkSignInRequired = SignInPath + "?reason=sign-in-required&returnUrl=" + SettingsPath;

    /// <summary>A link start whose session is older than the settings window: reauthenticate, then return.</summary>
    public const string LinkReauthenticationRequired =
        SignInPath + "?reason=reauthentication-required&returnUrl=" + SettingsPath;

    /// <summary>
    /// What a sign-in refusal adds when its start returns to the authorization resume path,
    /// so the sign-in page stays in its Continue Authorization mode.
    /// </summary>
    public const string ContinueAuthorization = "&continue=authorize";

    private const string SignInOutcomePrefix = SignInPath + "?reason=external-";

    /// <summary>
    /// The fixed sign-in page for a sign-in ceremony's refusal: <paramref name="location"/>,
    /// with <see cref="ContinueAuthorization"/> added when the start's sanitized return path is
    /// exactly the authorization resume path. Only a <c>/users/log-in?reason=external-*</c>
    /// location changes, so a link ceremony's pages and the success return path never do.
    /// </summary>
    public static string ForSignIn(string location, string? returnPath)
    {
        return string.Equals(returnPath, TargetReturnPaths.AuthorizationContinuePath, StringComparison.Ordinal)
            ? ContinuingAuthorization(location)
            : location;
    }

    /// <summary>
    /// <paramref name="location"/> with <see cref="ContinueAuthorization"/> added when it is a
    /// <c>/users/log-in?reason=external-*</c> page; any other location is returned unchanged.
    /// </summary>
    public static string ContinuingAuthorization(string location)
    {
        ArgumentNullException.ThrowIfNull(location);

        return location.StartsWith(SignInOutcomePrefix, StringComparison.Ordinal) &&
               !location.EndsWith(ContinueAuthorization, StringComparison.Ordinal)
            ? location + ContinueAuthorization
            : location;
    }
}

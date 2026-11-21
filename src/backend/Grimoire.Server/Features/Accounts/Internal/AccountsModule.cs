using System.Threading.RateLimiting;
using Grimoire.Server.Features.Accounts.Internal.Access;
using Grimoire.Server.Features.Accounts.Internal.Authorization;
using Grimoire.Server.Features.Accounts.Internal.Credentials;
using Grimoire.Server.Features.Accounts.Internal.External;
using Grimoire.Server.Features.Accounts.Internal.Http;
using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Accounts.Internal;

internal sealed class AccountsModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The Accounts context binds to the runtime mode's target-database connection
        // (the migration role in migrate, the web role elsewhere) through the gate-aware
        // interceptor. It never resolves a legacy connection.
        services.AddDbContextFactory<AccountsDbContext>((serviceProvider, options) =>
        {
            AccountsDbContextOptions.Configure(
                options,
                serviceProvider.GetRequiredService<TargetPlatformConnection>().ConnectionString);
            options.AddInterceptors(serviceProvider.GetRequiredService<ReadOnlyCommandInterceptor>());
        });

        // The OpenIddict stores resolve the same context, so they bind to the same
        // connection. The provider itself is registered with the authorization server.
        services.AddOpenIddict().AddCore(static options =>
            options.UseEntityFrameworkCore().UseDbContext<AccountsDbContext>());

        services.AddSingleton(new TargetAdoptedTable("public", "users"));
        services.AddSingleton(new TargetAdoptedTable("public", "external_identities"));
        services.AddSingleton<ITargetMigrationStep, IdentityShapeStep>();
        services.AddSingleton<ITargetMigrationStep, IdentityMigrationsStep>();
        services.AddSingleton<ITargetMigrationStep, CredentialProvisioningStep>();
        services.AddSingleton<ITargetMigrationStep, ProviderClientsStep>();
        services.AddSingleton<ITargetReadinessCheck, AccountsReadinessCheck>();
        services.AddAccountsAccess();

        AddWebServices(services);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        AccountEndpoints.Map(endpoints);
        ExternalSignInEndpoints.Map(endpoints);
        ProviderEndpoints.Map(endpoints);

        var options = endpoints.ServiceProvider.GetRequiredService<IOptions<AccountsOptions>>().Value;
        if (options.MailPreview.Enabled)
        {
            DevelopmentMailboxEndpoint.Map(endpoints);
        }
    }

    /// <summary>
    /// Browser sessions, policies, access, mail, and abuse controls. Nothing here is
    /// resolved outside <c>web</c>: the options validate only when a host starts, and
    /// pruning waits for the readiness gate.
    /// </summary>
    private static void AddWebServices(IServiceCollection services)
    {
        services
            .AddOptions<AccountsOptions>()
            .BindConfiguration(AccountsOptions.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AccountsOptions>, AccountsOptionsValidator>();

        // Host filtering (design Decision 6): only the issuer host, localhost, and
        // 127.0.0.1, so a DNS-rebinding page cannot reach /dev/mailbox or /app-api/**.
        services.AddSingleton<IPostConfigureOptions<HostFilteringOptions>, IssuerHostFiltering>();

        services.AddAccountsAuthentication();
        services.AddAppApiAntiforgery();

        // Upstream OpenID Connect (design Decision 9): one scheme per configured provider.
        services.AddExternalAuthentication();

        // The OpenIddict provider and bearer validation (design Decision 12), then the
        // bearer policies that name the validation scheme (design Decision 13).
        services.AddProvider();
        services.AddBearerPolicies();
        services.AddSingleton<ExternalRequestSession>();
        services.AddScoped<ExternalIdentityService>();
        services.AddSingleton<ExternalApprovalMailCap>();

        services.AddSingleton<BrowserSessionIssuer>();
        services.AddSingleton<IBrowserSessionStore, BrowserSessionStore>();
        services.AddSingleton<AccessMailCap>();
        services.AddScoped<AccessRequestService>();
        services.AddScoped<MagicLinkService>();
        services.AddScoped<SessionEndService>();

        // Passwords (design Decision 7): the shared framework's V3 hasher at its own
        // iteration count, behind the interface so tests can count verifications.
        services.TryAddSingleton<IPasswordHasher<AccountUser>, PasswordHasher<AccountUser>>();
        services.AddSingleton<AccountPasswordVerifier>();
        services.AddSingleton<PasswordFailureLimits>();
        services.AddSingleton<EmailChangeRequestLimits>();
        services.AddSingleton<IAccountRevocation, AccountCredentialRevocation>();
        services.AddScoped<PasswordSessionService>();
        services.AddScoped<PasswordReplacementService>();
        services.AddScoped<AccountSettingsService>();

        // Web-side background work: the worker runs only Operations' hosted services, and the
        // one-shot command modes run none. A host composing feature modules alone (no mode
        // registration) is treated as web.
        if (TargetRuntimeModeRegistration.Find(services)?.Mode is null or TargetRuntimeMode.Web)
        {
            services.AddHostedService<AccountsPruningService>();
        }

        services.AddSingleton<DevelopmentMailbox>();
        services.AddSingleton<IAccountMailer>(static serviceProvider =>
            serviceProvider.GetRequiredService<IOptions<AccountsOptions>>().Value.MailPreview.Enabled
                ? serviceProvider.GetRequiredService<DevelopmentMailbox>()
                : ActivatorUtilities.CreateInstance<UndeliveredAccountMailer>(serviceProvider));

        services.AddRateLimiter(static options =>
        {
            options.OnRejected = static async (context, cancellationToken) =>
            {
                var http = context.HttpContext;
                var policy = http.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
                TargetDiagnosticEvents.IdentityRateLimited(
                    http.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger(TargetDiagnosticEvents.IdentityCategory),
                    policy ?? "unknown");
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                        .ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                // The token endpoint answers in OAuth's own error format (design Decision 17).
                if (http.GetEndpoint()?.Metadata.GetMetadata<OAuthTokenEndpointMarker>() is not null)
                {
                    http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                    http.Response.Headers.CacheControl = "no-store";
                    http.Response.Headers.Pragma = "no-cache";
                    await http.Response.WriteAsJsonAsync(
                        new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["error"] = "temporarily_unavailable",
                            ["error_description"] = "Too many token requests. Try again later."
                        },
                        cancellationToken);
                    return;
                }

                // An external start is a top-level form post: a fixed page, not a problem body.
                if (http.GetEndpoint()?.Metadata.GetMetadata<ExternalStartRefusals>() is { } refusals)
                {
                    await new SeeOtherResult(refusals.For(http.Request, refusals.RateLimited)).ExecuteAsync(http);
                    return;
                }

                await TargetProblemResults
                    .Problem(
                        StatusCodes.Status429TooManyRequests,
                        "Too many requests. Try again later.",
                        ProblemTypes.RateLimited,
                        ProblemDetailsInstances.TargetApi)
                    .ExecuteAsync(http);
                _ = cancellationToken;
            };

            // Partitioned by the connection address only: X-Forwarded-For and the other
            // forwarded headers are never trusted (design Decision 17).
            options.AddPolicy(AccountEndpoints.AccessRequestRateLimit, static context =>
                PerClientPerMinute(context, static limits => limits.AccessRequestsPerMinute));

            // Runs in the middleware, so it refuses before any per-email password work.
            options.AddPolicy(AccountEndpoints.PasswordSessionRateLimit, static context =>
                PerClientPerMinute(context, static limits => limits.PasswordSessionsPerMinute));

            // Refuses before any session read, antiforgery check, or discovery request.
            options.AddPolicy(ExternalSignInEndpoints.StartRateLimit, static context =>
                PerClientPerMinute(context, static limits => limits.ExternalStartsPerMinute));

            options.AddPolicy(AccountExternalIdentityEndpoints.ApprovalPreviewRateLimit, static context =>
                PerClientPerMinute(context, static limits => limits.ExternalApprovalPreviewsPerMinute));

            // Runs before authentication, where OpenIddict validates the token request.
            options.AddPolicy(ProviderDefaults.TokenRateLimit, static context =>
                PerClientPerMinute(context, static limits => limits.TokenRequestsPerMinute));
        });
    }

    private static RateLimitPartition<string> PerClientPerMinute(
        HttpContext context,
        Func<AccountRateLimitOptions, int> permits)
    {
        var limits = context.RequestServices
            .GetRequiredService<IOptionsMonitor<AccountsOptions>>().CurrentValue.RateLimits;
        var permitLimit = permits(limits);
        return RateLimitPartition.GetFixedWindowLimiter(
            ClientAddress(context),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    }

    internal static string ClientAddress(HttpContext context)
    {
        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    private sealed class IssuerHostFiltering(IOptions<AccountsOptions> accounts) : IPostConfigureOptions<HostFilteringOptions>
    {
        public void PostConfigure(string? name, HostFilteringOptions options)
        {
            var hosts = new List<string> { "localhost", "127.0.0.1" };
            if (Uri.TryCreate(accounts.Value.Issuer, UriKind.Absolute, out var issuer) &&
                !hosts.Contains(issuer.Host, StringComparer.OrdinalIgnoreCase))
            {
                hosts.Insert(0, issuer.Host);
            }

            options.AllowedHosts = hosts;
            options.AllowEmptyHosts = false;
        }
    }
}

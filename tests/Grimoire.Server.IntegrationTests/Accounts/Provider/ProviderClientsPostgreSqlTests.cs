using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Grimoire.Server.Configuration;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.IntegrationTests.Accounts.Provider;

/// <summary>
/// <c>migrate</c> step 6 (Task 6.4): the checked-in manifest's reconciliation, its
/// refusal before any DDL, confidential secrets stored as hashes with rotation that
/// revokes the client's tokens, client-authenticated introspection, and the fact check
/// that forbids the web role TRUNCATE, REFERENCES, and TRIGGER on the tables
/// <c>migrate</c> writes.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class ProviderClientsPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string ConfidentialClientId = "confidential-test";
    private const string ConfidentialRedirect = "http://localhost:4100/test/callback";

    [Fact]
    public async Task MigrateRegistersTheCheckedInDocumentationClientAndRerunsUnchanged()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);

        var descriptor = await ReadClientAsync(ProviderFlowTestSupport.DocumentationClientId, cancellationToken);
        Assert.NotNull(descriptor);
        Assert.Equal(ClientTypes.Public, descriptor.ClientType);
        Assert.Equal(ConsentTypes.Implicit, descriptor.ConsentType);
        Assert.Null(descriptor.ClientSecret);
        Assert.Equal(["http://localhost:4100/api/docs/oauth2-redirect"], descriptor.RedirectUris.Select(static uri => uri.AbsoluteUri));
        Assert.Equal(
            new[]
            {
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.Revocation,
                Permissions.Endpoints.Token,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.GrantTypes.RefreshToken,
                Permissions.ResponseTypes.Code,
                Permissions.Prefixes.Scope + ApiScopes.CardsRead,
                Permissions.Prefixes.Scope + ApiScopes.CardsWrite,
                Permissions.Prefixes.Scope + ApiScopes.CatalogAdmin,
                Permissions.Prefixes.Scope + ApiScopes.CatalogRead,
                Permissions.Prefixes.Scope + ApiScopes.Email,
                Permissions.Prefixes.Scope + ApiScopes.Profile
            }.Order(StringComparer.Ordinal),
            descriptor.Permissions.Order(StringComparer.Ordinal));
        Assert.Equal([Requirements.Features.ProofKeyForCodeExchange], descriptor.Requirements);
        Assert.Equal(ApplicationTypes.Web, descriptor.ApplicationType);
        Assert.Empty(descriptor.Settings);
        Assert.Equal(0L, await fixture.ScalarTargetAdminAsync<long>(
            "SELECT count(*) FROM grimoire_identity.openiddict_scopes;",
            cancellationToken));

        using var logs = new TestLogCollectorProvider();
        await TargetServices.MigrateAsync(fixture.TargetSettings(), cancellationToken, logs: logs);
        var reconciled = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1419);
        Assert.Equal("unchanged", reconciled.Properties["outcome"]);
        Assert.Equal(1, reconciled.Properties["unchanged"]);

        // On a clean database the rerun leaves exactly the one declared client.
        Assert.Equal(1L, await fixture.ScalarTargetAdminAsync<long>(
            "SELECT count(*) FROM grimoire_identity.openiddict_applications;",
            cancellationToken));
    }

    [Fact]
    public async Task MigrateRepairsADriftedClientAndLeavesUndeclaredClientsAlone()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync(
            $"""
            UPDATE grimoire_identity.openiddict_applications
            SET "DisplayName" = 'drifted', "RedirectUris" = '["https://evil.example.test/callback"]'
            WHERE "ClientId" = '{ProviderFlowTestSupport.DocumentationClientId}';
            """,
            cancellationToken);
        await using (var services = MigratorOpenIddict())
        {
            await services.GetRequiredService<IOpenIddictApplicationManager>().CreateAsync(
                new OpenIddictApplicationDescriptor
                {
                    ClientId = "undeclared",
                    ClientType = ClientTypes.Public,
                    DisplayName = "Undeclared"
                },
                cancellationToken);
        }

        using var logs = new TestLogCollectorProvider();
        await TargetServices.MigrateAsync(fixture.TargetSettings(), cancellationToken, logs: logs);

        var repaired = await ReadClientAsync(ProviderFlowTestSupport.DocumentationClientId, cancellationToken);
        Assert.Equal("Grimoire API documentation", repaired!.DisplayName);
        Assert.Equal(["http://localhost:4100/api/docs/oauth2-redirect"], repaired.RedirectUris.Select(static uri => uri.AbsoluteUri));
        Assert.NotNull(await ReadClientAsync("undeclared", cancellationToken));
        var reconciled = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1419);
        Assert.Equal(1, reconciled.Properties["updated"]);
    }

    /// <summary>An invalid manifest refuses in step 1: the database is left exactly as it was.</summary>
    [Theory]
    [InlineData("Identity:Clients:bad:RedirectUris:0", "//evil.example.test/callback")]
    [InlineData("Identity:Clients:bad:RedirectUris:0", "https://evil.example.test/callback")]
    [InlineData("Identity:Clients:bad:Scopes:0", "offline_access")]
    [InlineData("Identity:Clients:bad:Type", "confidential")]
    [InlineData("Identity:Issuer", "")]
    public async Task InvalidManifestRefusesBeforeAnyChange(string key, string value)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        var settings = fixture.TargetSettings();
        settings["Identity:Clients:bad:DisplayName"] = "Bad";
        settings["Identity:Clients:bad:Type"] = "public";
        settings["Identity:Clients:bad:RedirectUris:0"] = "/callback";
        settings["Identity:Clients:bad:Scopes:0"] = "openid";
        settings[key] = value;
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var refusal = await Assert.ThrowsAsync<TargetConfigurationRefusedException>(() =>
            TargetServices.MigrateAsync(settings, cancellationToken));

        Assert.Equal(ProviderClientManifest.RefusalReason, refusal.Reason);
        Assert.DoesNotContain("evil", refusal.Message, StringComparison.Ordinal);

        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    /// <summary>The process reports the manifest's own reason and never echoes a value.</summary>
    [Fact]
    public async Task MigrateProcessReportsTheManifestReason()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        const string Sentinel = "manifest-secret-variable-7c41e2";

        var result = await RunMigrateAsync(
            new Dictionary<string, string?>
            {
                ["DOTNET_ENVIRONMENT"] = "Development",
                ["ConnectionStrings__Platform"] = fixture.TargetWebConnectionString,
                ["ConnectionStrings__PlatformMigrations"] = fixture.TargetMigratorConnectionString,
                ["Target__Platform__WebRole"] = PostgreSqlFixture.TargetWeb,
                ["Identity__Clients__probe__DisplayName"] = "Probe",
                ["Identity__Clients__probe__Type"] = "confidential",
                ["Identity__Clients__probe__SecretVariable"] = "GRIMOIRE_UNSET_" + Guid.NewGuid().ToString("N"),
                ["Identity__Clients__probe__RedirectUris__0"] = "/" + Sentinel,
                ["Identity__Clients__probe__Scopes__0"] = "openid"
            },
            cancellationToken);

        Assert.Equal(1, result.ExitCode);
        var combined = result.StandardOutput + "\n" + result.StandardError;
        Assert.DoesNotContain(Sentinel, combined, StringComparison.Ordinal);
        Assert.DoesNotContain("GRIMOIRE_UNSET_", combined, StringComparison.Ordinal);
        var boundary = combined
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static line => JsonElement.Parse(line))
            .Single(static line => line.GetProperty("EventId").GetInt32() == 1900);
        Assert.Equal("target_client_manifest_invalid", boundary.GetProperty("State").GetProperty("reason").GetString());
    }

    /// <summary>
    /// A confidential client authenticates with its secret, introspects its own tokens
    /// without <c>offline_access</c>, and a rotated secret replaces the stored hash and
    /// revokes everything issued under the old one at once.
    /// </summary>
    [Fact]
    public async Task ConfidentialSecretRotationRevokesTheClientsTokens()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var variable = "GRIMOIRE_TEST_CLIENT_SECRET_" + Guid.NewGuid().ToString("N");
        var oldSecret = "old-" + Guid.NewGuid().ToString("N");
        var newSecret = "new-" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(variable, oldSecret);
        try
        {
            await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
            await TargetServices.MigrateAsync(ConfidentialSettings(variable), cancellationToken);
            var stored = await fixture.ScalarTargetAdminAsync<string>(
                $"SELECT \"ClientSecret\" FROM grimoire_identity.openiddict_applications WHERE \"ClientId\" = '{ConfidentialClientId}';",
                cancellationToken);
            Assert.DoesNotContain(oldSecret, stored, StringComparison.Ordinal);

            await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken, reset: false);
            host.Session.UserId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "confidential@example.test", cancellationToken);
            var tokens = await RunConfidentialFlowAsync(host, oldSecret, cancellationToken);

            // Introspection: the client's own tokens, never offline_access.
            foreach (var token in new[] { tokens.AccessToken, tokens.RefreshToken! })
            {
                var introspection = await IntrospectAsync(host, oldSecret, token, cancellationToken);
                Assert.True(introspection.GetProperty("active").GetBoolean());

                // OpenIddict returns scope only to an audience caller; whenever it does,
                // offline_access is removed.
                if (introspection.TryGetProperty("scope", out var scope))
                {
                    Assert.DoesNotContain(Scopes.OfflineAccess, scope.GetString()!.Split(' '));
                }

                Assert.Equal(host.Session.UserId.ToString(), introspection.GetProperty("sub").GetString());
                Assert.False(introspection.TryGetProperty("email", out _));
            }

            // The public documentation client cannot introspect at all.
            using (var publicIntrospection = await ProviderFlowTestSupport.PostFormAsync(
                host.Client,
                ProviderDefaults.IntrospectionPath,
                new Dictionary<string, string?>
                {
                    [Parameters.Token] = tokens.AccessToken,
                    [Parameters.ClientId] = ProviderFlowTestSupport.DocumentationClientId
                },
                cancellationToken))
            {
                Assert.True(publicIntrospection.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized);
                Assert.DoesNotContain("active", await publicIntrospection.Content.ReadAsStringAsync(cancellationToken), StringComparison.Ordinal);
            }

            Environment.SetEnvironmentVariable(variable, newSecret);
            using var logs = new TestLogCollectorProvider();
            await TargetServices.MigrateAsync(ConfidentialSettings(variable), cancellationToken, logs: logs);
            var reconciled = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1419);
            Assert.Equal(1, reconciled.Properties["rotated"]);

            // The old secret no longer authenticates; everything issued under it is revoked.
            using (var oldSecretRefresh = await RefreshConfidentialAsync(host, oldSecret, tokens.RefreshToken!, cancellationToken))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, oldSecretRefresh.StatusCode);
            }

            using (var revokedRefresh = await RefreshConfidentialAsync(host, newSecret, tokens.RefreshToken!, cancellationToken))
            {
                Assert.Equal(HttpStatusCode.BadRequest, revokedRefresh.StatusCode);
            }

            Assert.Equal(HttpStatusCode.Unauthorized, await host.UserInfoStatusAsync(tokens.AccessToken, cancellationToken));
            Assert.False((await IntrospectAsync(host, newSecret, tokens.AccessToken, cancellationToken))
                .GetProperty("active").GetBoolean());

            // The new secret works for a new flow.
            var fresh = await RunConfidentialFlowAsync(host, newSecret, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, await host.UserInfoStatusAsync(fresh.AccessToken, cancellationToken));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    /// <summary>
    /// A confidential client also authenticates with <c>client_secret_post</c>: the secret
    /// in the form body redeems a code and refreshes, and a wrong form-body secret is
    /// <c>invalid_client</c> in OAuth's own error format.
    /// </summary>
    [Fact]
    public async Task ConfidentialClientAuthenticatesWithClientSecretPost()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var variable = "GRIMOIRE_TEST_CLIENT_SECRET_" + Guid.NewGuid().ToString("N");
        var secret = "post-" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(variable, secret);
        try
        {
            await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
            await TargetServices.MigrateAsync(ConfidentialSettings(variable), cancellationToken);
            await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken, reset: false);
            host.Session.UserId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "secret.post@example.test", cancellationToken);
            var request = ProviderAuthorizationRequest.ForDocumentationClient() with
            {
                ClientId = ConfidentialClientId,
                RedirectUri = ConfidentialRedirect
            };
            var code = await ProviderFlowTestSupport.AuthorizeAsync(host.Client, request, cancellationToken);
            Task<HttpResponseMessage> RedeemWithPostAsync(string clientSecret) =>
                ProviderFlowTestSupport.PostFormAsync(
                    host.Client,
                    ProviderDefaults.TokenPath,
                    new Dictionary<string, string?>
                    {
                        [Parameters.GrantType] = GrantTypes.AuthorizationCode,
                        [Parameters.ClientId] = ConfidentialClientId,
                        [Parameters.ClientSecret] = clientSecret,
                        [Parameters.Code] = code,
                        [Parameters.RedirectUri] = request.RedirectUri,
                        [Parameters.CodeVerifier] = request.Pkce.Verifier
                    },
                    cancellationToken);
            Task<HttpResponseMessage> RefreshWithPostAsync(string refreshToken, string clientSecret) =>
                ProviderFlowTestSupport.PostFormAsync(
                    host.Client,
                    ProviderDefaults.TokenPath,
                    new Dictionary<string, string?>
                    {
                        [Parameters.GrantType] = GrantTypes.RefreshToken,
                        [Parameters.ClientId] = ConfidentialClientId,
                        [Parameters.ClientSecret] = clientSecret,
                        [Parameters.RefreshToken] = refreshToken
                    },
                    cancellationToken);

            // A wrong form-body secret is refused before the code is spent.
            using (var wrong = await RedeemWithPostAsync("wrong-" + secret))
            {
                await ProviderSpikeTests.AssertProtocolErrorAsync(wrong, HttpStatusCode.Unauthorized, Errors.InvalidClient, cancellationToken);
            }

            ProviderTokens tokens;
            using (var redeemed = await RedeemWithPostAsync(secret))
            {
                tokens = await ProviderFlowTestSupport.ReadTokensAsync(redeemed, cancellationToken);
            }

            Assert.NotNull(tokens.RefreshToken);
            Assert.Equal(HttpStatusCode.OK, await host.UserInfoStatusAsync(tokens.AccessToken, cancellationToken));

            using (var wrongRefresh = await RefreshWithPostAsync(tokens.RefreshToken!, "wrong-" + secret))
            {
                await ProviderSpikeTests.AssertProtocolErrorAsync(wrongRefresh, HttpStatusCode.Unauthorized, Errors.InvalidClient, cancellationToken);
            }

            using (var refreshed = await RefreshWithPostAsync(tokens.RefreshToken!, secret))
            {
                var rotated = await ProviderFlowTestSupport.ReadTokensAsync(refreshed, cancellationToken);
                Assert.NotEqual(tokens.RefreshToken, rotated.RefreshToken);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    /// <summary>
    /// The manifest owns the application type and the per-client settings: a planted
    /// <c>native</c> type and <c>tkn_lft:*</c> lifetime overrides, which would let tokens
    /// outlive the 14-day ceiling, are replaced on the next run.
    /// </summary>
    [Fact]
    public async Task MigrateRemovesPlantedLifetimeSettingsAndApplicationType()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        var planted = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            [Settings.TokenLifetimes.RefreshToken] = "365.00:00:00",
            [Settings.TokenLifetimes.AccessToken] = "30.00:00:00"
        });
        await fixture.ExecuteTargetAdminAsync(
            $"""
            UPDATE grimoire_identity.openiddict_applications
            SET "Settings" = '{planted}', "ApplicationType" = '{ApplicationTypes.Native}'
            WHERE "ClientId" = '{ProviderFlowTestSupport.DocumentationClientId}';
            """,
            cancellationToken);
        var drifted = await ReadClientAsync(ProviderFlowTestSupport.DocumentationClientId, cancellationToken);
        Assert.Equal(2, drifted!.Settings.Count);

        using var logs = new TestLogCollectorProvider();
        await TargetServices.MigrateAsync(fixture.TargetSettings(), cancellationToken, logs: logs);

        var repaired = await ReadClientAsync(ProviderFlowTestSupport.DocumentationClientId, cancellationToken);
        Assert.Empty(repaired!.Settings);
        Assert.Equal(ApplicationTypes.Web, repaired.ApplicationType);
        var reconciled = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1419);
        Assert.Equal(1, reconciled.Properties["updated"]);
    }

    /// <summary>
    /// A rotation that fails part-way changes nothing: revocation and the new hash commit
    /// together, so the old hash still fails to verify the new secret and the next run
    /// repeats the whole rotation. A trigger injects the failure either in the token
    /// revocation or in the hash update that follows it. Replacing the hash before
    /// revoking, outside one transaction, fails the first case: the old secret stops
    /// working, the tokens stay valid, and no later run revokes them.
    /// </summary>
    [Theory]
    [InlineData("openiddict_tokens", "NEW.\"Status\" = 'revoked'")]
    [InlineData("openiddict_applications", "OLD.\"ClientSecret\" IS DISTINCT FROM NEW.\"ClientSecret\"")]
    public async Task AFailedRotationChangesNothingAndTheNextRunRevokes(string table, string condition)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var variable = "GRIMOIRE_TEST_CLIENT_SECRET_" + Guid.NewGuid().ToString("N");
        var oldSecret = "old-" + Guid.NewGuid().ToString("N");
        var newSecret = "new-" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(variable, oldSecret);
        try
        {
            await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
            await TargetServices.MigrateAsync(ConfidentialSettings(variable), cancellationToken);
            await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken, reset: false);
            host.Session.UserId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "failed.rotation@example.test", cancellationToken);
            var tokens = await RunConfidentialFlowAsync(host, oldSecret, cancellationToken);
            Assert.Equal(0L, await RevokedCountAsync(cancellationToken));

            await fixture.ExecuteTargetAdminAsync(
                $"""
                CREATE FUNCTION grimoire_identity.test_refuse_rotation() RETURNS trigger
                LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'injected rotation failure'; END $$;
                CREATE TRIGGER test_refuse_rotation
                BEFORE UPDATE ON grimoire_identity.{table}
                FOR EACH ROW WHEN ({condition})
                EXECUTE FUNCTION grimoire_identity.test_refuse_rotation();
                """,
                cancellationToken);
            Environment.SetEnvironmentVariable(variable, newSecret);
            await Assert.ThrowsAnyAsync<Exception>(() => TargetServices.MigrateAsync(ConfidentialSettings(variable), cancellationToken));

            // Nothing was revoked and the old secret still authenticates.
            Assert.Equal(0L, await RevokedCountAsync(cancellationToken));
            Assert.Equal(HttpStatusCode.OK, await host.UserInfoStatusAsync(tokens.AccessToken, cancellationToken));
            Assert.True((await IntrospectAsync(host, oldSecret, tokens.AccessToken, cancellationToken)).GetProperty("active").GetBoolean());

            await fixture.ExecuteTargetAdminAsync(
                $"""
                DROP TRIGGER test_refuse_rotation ON grimoire_identity.{table};
                DROP FUNCTION grimoire_identity.test_refuse_rotation();
                """,
                cancellationToken);
            using var logs = new TestLogCollectorProvider();
            await TargetServices.MigrateAsync(ConfidentialSettings(variable), cancellationToken, logs: logs);

            Assert.Equal(1, Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1419).Properties["rotated"]);
            Assert.Equal(0L, await fixture.ScalarTargetAdminAsync<long>(
                ClientTokensSql("t.\"Status\" <> 'revoked'"),
                cancellationToken));
            Assert.Equal(HttpStatusCode.Unauthorized, await host.UserInfoStatusAsync(tokens.AccessToken, cancellationToken));
            using var refresh = await RefreshConfidentialAsync(host, newSecret, tokens.RefreshToken!, cancellationToken);
            Assert.Equal(HttpStatusCode.BadRequest, refresh.StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }

        Task<long> RevokedCountAsync(CancellationToken cancellationToken) =>
            fixture.ScalarTargetAdminAsync<long>(ClientTokensSql("t.\"Status\" = 'revoked'"), cancellationToken);

        static string ClientTokensSql(string condition) =>
            $"""
            SELECT count(*) FROM grimoire_identity.openiddict_tokens AS t
            JOIN grimoire_identity.openiddict_applications AS a ON a."Id" = t."ApplicationId"
            WHERE a."ClientId" = '{ConfidentialClientId}' AND {condition};
            """;
    }

    /// <summary>
    /// Decision 17 redaction for the provider: code redemption, UserInfo, introspection,
    /// refresh rotation, refresh reuse, revocation, code reuse, a wrong client secret, and
    /// a secret rotation by <c>migrate</c>, with every category at the shipped level. No
    /// client secret, code, verifier, access, refresh, or ID token, link token, cookie, or
    /// email appears in any log entry.
    /// </summary>
    [Fact]
    public async Task ProviderPathsLogNoProhibitedValues()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        const string Email = "Provider.Redaction@Example.test";
        var variable = "GRIMOIRE_TEST_CLIENT_SECRET_" + Guid.NewGuid().ToString("N");
        var oldSecret = "old-" + Guid.NewGuid().ToString("N");
        var newSecret = "new-" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(variable, oldSecret);
        try
        {
            using var migrateLogs = new TestLogCollectorProvider();
            await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
            await TargetServices.MigrateAsync(ConfidentialSettings(variable), cancellationToken, logs: migrateLogs);
            await using var host = await ProviderTestHost.StartAsync(fixture, cancellationToken, reset: false, stubAuthorization: false);
            var request = ProviderAuthorizationRequest.ForDocumentationClient() with
            {
                ClientId = ConfidentialClientId,
                RedirectUri = ConfidentialRedirect
            };
            var oldBasic = (Action<HttpRequestMessage>)(message =>
                message.Headers.Authorization = ProviderTestHost.BasicAuthentication(ConfidentialClientId, oldSecret));

            var (browser, _, code, issued) = await host.SignInThroughBrowserAsync(Email, request, cancellationToken, oldBasic);
            Assert.Equal(HttpStatusCode.OK, await host.UserInfoStatusAsync(issued.AccessToken, cancellationToken));
            Assert.True((await IntrospectAsync(host, oldSecret, issued.RefreshToken!, cancellationToken)).GetProperty("active").GetBoolean());

            ProviderTokens rotated;
            using (var refreshed = await RefreshConfidentialAsync(host, oldSecret, issued.RefreshToken!, cancellationToken))
            {
                rotated = await ProviderFlowTestSupport.ReadTokensAsync(refreshed, cancellationToken);
            }

            using (var reuse = await RefreshConfidentialAsync(host, oldSecret, issued.RefreshToken!, cancellationToken))
            {
                Assert.Equal(HttpStatusCode.BadRequest, reuse.StatusCode);
            }

            using (var revoked = await ProviderFlowTestSupport.PostFormAsync(
                host.Client,
                ProviderDefaults.RevocationPath,
                ProviderTestHost.TokenForm(rotated.RefreshToken!),
                cancellationToken,
                oldBasic))
            {
                Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
            }

            using (var codeReuse = await ProviderFlowTestSupport.PostFormAsync(
                host.Client,
                ProviderDefaults.TokenPath,
                new Dictionary<string, string?>
                {
                    [Parameters.GrantType] = GrantTypes.AuthorizationCode,
                    [Parameters.Code] = code,
                    [Parameters.RedirectUri] = request.RedirectUri,
                    [Parameters.CodeVerifier] = request.Pkce.Verifier
                },
                cancellationToken,
                oldBasic))
            {
                Assert.Equal(HttpStatusCode.BadRequest, codeReuse.StatusCode);
            }

            Assert.Equal(HttpStatusCode.Unauthorized, await host.UserInfoStatusAsync(rotated.AccessToken, cancellationToken));
            using (var wrongSecret = await RefreshConfidentialAsync(host, newSecret, rotated.RefreshToken!, cancellationToken))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, wrongSecret.StatusCode);
            }

            Environment.SetEnvironmentVariable(variable, newSecret);
            await TargetServices.MigrateAsync(ConfidentialSettings(variable), cancellationToken, logs: migrateLogs);
            Assert.Contains(migrateLogs.Entries, static entry => entry.EventId.Id == 1419 && Equals(entry.Properties["rotated"], 1));

            var emitted = string.Join(
                '\n',
                host.Logs.Entries.Concat(migrateLogs.Entries).Select(static entry => entry.SearchableText));
            Assert.Contains(host.Logs.Entries, static entry => entry.EventId.Id == 1401);
            var prohibited = new List<string>
            {
                Email,
                Email.ToLowerInvariant(),
                "Provider.Redaction",
                oldSecret,
                newSecret,
                code,
                request.Pkce.Verifier,
                request.Pkce.Challenge,
                CapturingAccountMailer.TokenOf(host.Mailer.Messages[^1]),
                browser.SessionCookie!
            };
            foreach (var tokens in new[] { issued, rotated })
            {
                prohibited.Add(tokens.AccessToken);
                prohibited.Add(tokens.AccessToken.Split('.')[2]);
                prohibited.Add(tokens.RefreshToken!);
                if (tokens.IdToken is { } idToken)
                {
                    prohibited.Add(idToken);
                    prohibited.Add(idToken.Split('.')[2]);
                }
            }

            Assert.NotNull(issued.IdToken);

            foreach (var value in prohibited)
            {
                Assert.DoesNotContain(value, emitted, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    /// <summary>
    /// The Slice 2 obligation for Task 6.4: migrate writes token and authorization rows,
    /// so the web role may not truncate, reference, or attach a trigger to them, through
    /// any path.
    /// </summary>
    [Theory]
    [InlineData("GRANT TRIGGER ON TABLE grimoire_identity.openiddict_tokens TO PUBLIC;")]
    [InlineData("GRANT TRIGGER ON TABLE grimoire_identity.openiddict_authorizations TO PUBLIC;")]
    [InlineData("GRANT TRUNCATE ON TABLE grimoire_identity.openiddict_tokens TO PUBLIC;")]
    [InlineData("GRANT REFERENCES ON TABLE grimoire_identity.browser_sessions TO PUBLIC;")]
    [InlineData("GRANT REFERENCES (id) ON TABLE grimoire_identity.one_time_tokens TO PUBLIC;")]
    [InlineData("GRANT TRIGGER ON TABLE grimoire_identity.openiddict_applications TO PUBLIC;")]
    public async Task WebRoleCannotTruncateReferenceOrTriggerTablesMigrateWrites(string setupSql)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync(setupSql, cancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.MigrateAsync(cancellationToken));

        Assert.True(
            exception.Message.Contains("it can truncate, reference, or add a trigger to an identity session, token, or authorization table", StringComparison.Ordinal) ||
            exception.Message.Contains("it can write credentials, the client or scope store, or the identity migration history", StringComparison.Ordinal),
            exception.Message);
    }

    private Dictionary<string, string?> ConfidentialSettings(string variable)
    {
        var settings = fixture.TargetSettings();
        settings[$"Identity:Clients:{ConfidentialClientId}:DisplayName"] = "Confidential test client";
        settings[$"Identity:Clients:{ConfidentialClientId}:Type"] = "confidential";
        settings[$"Identity:Clients:{ConfidentialClientId}:SecretVariable"] = variable;
        settings[$"Identity:Clients:{ConfidentialClientId}:RedirectUris:0"] = "/test/callback";
        settings[$"Identity:Clients:{ConfidentialClientId}:AllowRefreshTokens"] = "true";
        settings[$"Identity:Clients:{ConfidentialClientId}:AllowIntrospection"] = "true";
        for (var index = 0; index < ApiScopes.All.Count; index++)
        {
            settings[$"Identity:Clients:{ConfidentialClientId}:Scopes:{index}"] = ApiScopes.All[index];
        }

        return settings;
    }

    private static async Task<ProviderTokens> RunConfidentialFlowAsync(
        ProviderTestHost host,
        string secret,
        CancellationToken cancellationToken)
    {
        var request = ProviderAuthorizationRequest.ForDocumentationClient() with
        {
            ClientId = ConfidentialClientId,
            RedirectUri = ConfidentialRedirect
        };
        var code = await ProviderFlowTestSupport.AuthorizeAsync(host.Client, request, cancellationToken);
        using var response = await ProviderFlowTestSupport.PostFormAsync(
            host.Client,
            ProviderDefaults.TokenPath,
            new Dictionary<string, string?>
            {
                [Parameters.GrantType] = GrantTypes.AuthorizationCode,
                [Parameters.Code] = code,
                [Parameters.RedirectUri] = request.RedirectUri,
                [Parameters.CodeVerifier] = request.Pkce.Verifier
            },
            cancellationToken,
            message => message.Headers.Authorization = ProviderTestHost.BasicAuthentication(ConfidentialClientId, secret));
        return await ProviderFlowTestSupport.ReadTokensAsync(response, cancellationToken);
    }

    private static Task<HttpResponseMessage> RefreshConfidentialAsync(
        ProviderTestHost host,
        string secret,
        string refreshToken,
        CancellationToken cancellationToken)
    {
        return ProviderFlowTestSupport.PostFormAsync(
            host.Client,
            ProviderDefaults.TokenPath,
            new Dictionary<string, string?>
            {
                [Parameters.GrantType] = GrantTypes.RefreshToken,
                [Parameters.RefreshToken] = refreshToken
            },
            cancellationToken,
            message => message.Headers.Authorization = ProviderTestHost.BasicAuthentication(ConfidentialClientId, secret));
    }

    private static async Task<JsonElement> IntrospectAsync(
        ProviderTestHost host,
        string secret,
        string token,
        CancellationToken cancellationToken)
    {
        using var response = await ProviderFlowTestSupport.PostFormAsync(
            host.Client,
            ProviderDefaults.IntrospectionPath,
            ProviderTestHost.TokenForm(token),
            cancellationToken,
            message => message.Headers.Authorization = ProviderTestHost.BasicAuthentication(ConfidentialClientId, secret));
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"introspection returned {(int)response.StatusCode}: {body}");
        return JsonElement.Parse(body);
    }

    private async Task<OpenIddictApplicationDescriptor?> ReadClientAsync(string clientId, CancellationToken cancellationToken)
    {
        await using var services = MigratorOpenIddict();
        var applications = services.GetRequiredService<IOpenIddictApplicationManager>();
        var application = await applications.FindByClientIdAsync(clientId, cancellationToken);
        if (application is null)
        {
            return null;
        }

        var descriptor = new OpenIddictApplicationDescriptor();
        await applications.PopulateAsync(descriptor, application, cancellationToken);
        return descriptor;
    }

    private ServiceProvider MigratorOpenIddict()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AccountsDbContext>(options =>
            AccountsDbContextOptions.Configure(options, fixture.TargetMigratorConnectionString));
        services.AddOpenIddict().AddCore(static options =>
            options.UseEntityFrameworkCore().UseDbContext<AccountsDbContext>());
        return services.BuildServiceProvider();
    }

    private static async Task<(int ExitCode, string StandardOutput, string StandardError)> RunMigrateAsync(
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken cancellationToken)
    {
        var serverAssembly = typeof(Program).Assembly.Location;
        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            WorkingDirectory = Path.GetDirectoryName(serverAssembly)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add(serverAssembly);
        startInfo.ArgumentList.Add("migrate");
        foreach (var (key, value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Target process could not be started.");
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return (process.ExitCode, await stdout, await stderr);
    }
}

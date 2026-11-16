using Grimoire.Server.Features.Accounts.Internal;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// The Accounts persistence slice against PostgreSQL 16: adopted-table mappings,
/// target-owned identity tables, credential provisioning, and the credential audit.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class AccountsPostgreSqlTests(PostgreSqlFixture fixture)
{
    [Fact]
    public async Task AdoptedTimestampsRoundTripAsUtcWholeSecondsAndRejectOtherKinds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await OpenWebGateAsync(cancellationToken);
        var userId = Guid.NewGuid();
        var written = new DateTime(2026, 11, 13, 12, 34, 56, 789, DateTimeKind.Utc);

        await using (var context = CreateWebContext())
        {
            context.Users.Add(NewUser(userId, "round-trip@example.test", written));
            await context.SaveChangesAsync(cancellationToken);
        }

        await using (var context = CreateWebContext())
        {
            var user = await context.Users.AsNoTracking().SingleAsync(user => user.Id == userId, cancellationToken);
            Assert.Equal(new DateTime(2026, 11, 13, 12, 34, 56, DateTimeKind.Utc), user.InsertedAt);
            Assert.Equal(DateTimeKind.Utc, user.InsertedAt.Kind);
            Assert.Equal(DateTimeKind.Utc, user.LastLoginAt!.Value.Kind);
        }

        foreach (var kind in new[] { DateTimeKind.Local, DateTimeKind.Unspecified })
        {
            await using var context = CreateWebContext();
            context.Users.Add(NewUser(
                Guid.NewGuid(),
                $"{kind}@example.test",
                DateTime.SpecifyKind(written, kind)));

            var exception = await Assert.ThrowsAnyAsync<Exception>(() => context.SaveChangesAsync(cancellationToken));
            Assert.Contains(
                Flatten(exception),
                static inner => inner is ArgumentException &&
                    inner.Message.Contains("must be UTC", StringComparison.Ordinal));
        }

        Assert.Equal(1, await fixture.ScalarTargetAdminAsync<long>("SELECT count(*) FROM public.users", cancellationToken));
    }

    /// <summary>
    /// Each target context connects as its mode's role: the migration role in
    /// <c>migrate</c>, the web role in <c>web</c> and <c>inspect-legacy</c>.
    /// </summary>
    [Theory]
    [InlineData(TargetRuntimeMode.Migrate, PostgreSqlFixture.TargetMigrator)]
    [InlineData(TargetRuntimeMode.Web, PostgreSqlFixture.TargetWeb)]
    [InlineData(TargetRuntimeMode.InspectLegacy, PostgreSqlFixture.TargetWeb)]
    public async Task EveryTargetContextConnectsAsItsModesRole(TargetRuntimeMode mode, string role)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await using var services = TargetServices.Create(mode, fixture.TargetSettings());

        await using (var platform = await services
            .GetRequiredService<IDbContextFactory<PlatformDbContext>>()
            .CreateDbContextAsync(cancellationToken))
        {
            Assert.Equal(role, await CurrentUserAsync(platform, cancellationToken));
        }

        await using (var accounts = await services
            .GetRequiredService<IDbContextFactory<AccountsDbContext>>()
            .CreateDbContextAsync(cancellationToken))
        {
            Assert.Equal(role, await CurrentUserAsync(accounts, cancellationToken));
        }
    }

    /// <summary>
    /// A web process that starts on a clean database loads Npgsql's types before
    /// <c>migrate</c> creates <c>citext</c>. Once migrate runs, the same process opens
    /// its gate and writes and reads a <c>citext</c> column through its own context
    /// factory, without a restart.
    /// </summary>
    [Fact]
    public async Task WebStartedBeforeMigrateUsesCitextOnceTheGateOpensWithoutARestart()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await using var web = TargetServices.Create(TargetRuntimeMode.Web, fixture.TargetSettings());
        var monitor = web.GetRequiredService<TargetReadinessMonitor>();
        Assert.Equal(TargetReadinessState.Pending, (await monitor.CheckNowAsync(cancellationToken)).State);

        await fixture.MigrateAsync(cancellationToken);
        Assert.Equal(TargetReadinessState.Open, (await monitor.CheckNowAsync(cancellationToken)).State);

        var contexts = web.GetRequiredService<IDbContextFactory<AccountsDbContext>>();
        var userId = Guid.NewGuid();
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            context.Users.Add(NewUser(userId, "Mixed.Case@Example.Test", DateTime.UtcNow));
            await context.SaveChangesAsync(cancellationToken);
        }

        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            var user = await context.Users
                .AsNoTracking()
                .SingleAsync(user => user.Email == "mixed.case@example.test", cancellationToken);
            Assert.Equal(userId, user.Id);
            Assert.Equal("Mixed.Case@Example.Test", user.Email);
        }
    }

    /// <summary>
    /// Adoption keeps every Phoenix identifier, and the Phoenix and target tables that
    /// reference a user still cascade when that user is deleted.
    /// </summary>
    [Fact]
    public async Task AdoptionKeepsIdentifiersAndUserDeletionCascadesToEveryReferencingTable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.CreatePhoenixIdentityAsync(cancellationToken);
        var before = await ReadIdentifiersAsync(cancellationToken);
        await fixture.MigrateAsync(
            cancellationToken,
            new TargetMigrationArguments(false, await fixture.ReadTargetIdentityAsync(cancellationToken), null));
        Assert.Equal(before, await ReadIdentifiersAsync(cancellationToken));
        await OpenWebGateAsync(cancellationToken);

        var userId = await fixture.ScalarTargetAdminAsync<Guid>(
            "SELECT user_id FROM public.users_tokens ORDER BY id LIMIT 1",
            cancellationToken);
        await using (var context = CreateWebContext())
        {
            context.BrowserSessions.Add(new BrowserSession
            {
                Id = Guid.NewGuid(),
                KeyDigest = new byte[32],
                UserId = userId,
                CreatedAt = DateTimeOffset.UtcNow,
                AuthenticatedAt = DateTimeOffset.UtcNow,
                AuthenticationMethod = "password",
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(1)
            });
            context.OneTimeTokens.Add(new OneTimeToken
            {
                Id = Guid.NewGuid(),
                TokenDigest = new byte[32],
                Purpose = "confirm",
                UserId = userId,
                BoundEmail = "cascade@example.test",
                CreatedAt = DateTimeOffset.UtcNow,
                ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
                Payload = "{}"
            });
            await context.SaveChangesAsync(cancellationToken);
        }

        await fixture.ExecuteTargetAdminAsync($"DELETE FROM public.users WHERE id = '{userId}';", cancellationToken);

        foreach (var table in new[]
        {
            "public.users_tokens",
            "public.external_identities",
            "grimoire_identity.browser_sessions",
            "grimoire_identity.one_time_tokens"
        })
        {
            Assert.Equal(
                0,
                await fixture.ScalarTargetAdminAsync<long>(
                    $"SELECT count(*) FROM {table} WHERE user_id = '{userId}'",
                    cancellationToken));
        }
    }

    [Fact]
    public async Task OneTimeTokenPayloadAboveTheLimitIsRejected()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await OpenWebGateAsync(cancellationToken);
        var userId = Guid.NewGuid();
        await using var context = CreateWebContext();
        context.Users.Add(NewUser(userId, "payload@example.test", DateTime.UtcNow));
        context.OneTimeTokens.Add(new OneTimeToken
        {
            Id = Guid.NewGuid(),
            TokenDigest = new byte[32],
            Purpose = "confirm",
            UserId = userId,
            BoundEmail = "payload@example.test",
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
            Payload = $"{{\"value\":\"{new string('x', OneTimeToken.MaxPayloadBytes)}\"}}"
        });

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellationToken));

        var postgres = Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, postgres.SqlState);
        Assert.Equal("ck_one_time_tokens_payload_size", postgres.ConstraintName);
    }

    /// <summary>
    /// Concurrent runs serialize on the advisory lock; together and on rerun they
    /// provision exactly one active credential per purpose and never replace one.
    /// </summary>
    [Fact]
    public async Task ConcurrentAndRepeatedMigrateRunsProvisionOneActiveCredentialPerPurpose()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);

        await Task.WhenAll(fixture.MigrateAsync(cancellationToken), fixture.MigrateAsync(cancellationToken));
        var first = await ReadCredentialsAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);

        Assert.Equal(
            ["encryption|active|A256", "signing|active|RS512"],
            first.Select(static credential => credential.Split('|', 4)[0..3]).Select(static parts => string.Join('|', parts)));
        Assert.Equal(first, await ReadCredentialsAsync(cancellationToken));
        Assert.Equal(1, await fixture.ScalarTargetAdminAsync<long>(
            "SELECT count(*) FROM grimoire_platform.target_database_marker",
            cancellationToken));
        Assert.Equal(TargetReadinessState.Open, (await CheckWebReadinessAsync(cancellationToken)).State);
    }

    [Fact]
    public async Task MissingCredentialsKeepWebPendingUntilMigrateProvisionsThem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync(
            "DELETE FROM grimoire_identity.credentials WHERE purpose = 'encryption';",
            cancellationToken);

        var pending = await CheckWebReadinessAsync(cancellationToken);
        Assert.Equal(TargetReadinessState.Pending, pending.State);
        Assert.Equal(AccountsReadinessCheck.CredentialsMissingReason, pending.Reason);

        await fixture.MigrateAsync(cancellationToken);
        Assert.Equal(TargetReadinessState.Open, (await CheckWebReadinessAsync(cancellationToken)).State);
    }

    [Theory]
    [InlineData("UPDATE grimoire_identity.credentials SET protected_material = 'bm90LXByb3RlY3RlZA==' WHERE purpose = 'signing';", "signing_unprotect")]
    [InlineData("UPDATE grimoire_identity.credentials SET public_material = NULL WHERE purpose = 'signing';", "signing_metadata")]
    [InlineData("UPDATE grimoire_identity.credentials SET public_material = 'AAAA' WHERE purpose = 'signing';", "signing_format")]
    [InlineData("UPDATE grimoire_identity.credentials SET protected_material = (SELECT protected_material FROM grimoire_identity.credentials WHERE purpose = 'signing') WHERE purpose = 'encryption';", "encryption_key_size")]
    public async Task TamperedCredentialRefusesWebReadiness(string tamperSql, string failureToken)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync(tamperSql, cancellationToken);

        var snapshot = await CheckWebReadinessAsync(cancellationToken);

        Assert.Equal(TargetReadinessState.Refused, snapshot.State);
        Assert.Equal(TargetDatabaseRefusalReasons.CredentialAuditFailed, snapshot.Reason);
        Assert.Equal(failureToken, snapshot.Refusal!.ObjectClass);
    }

    /// <summary>
    /// The catalog inspection runs only after its guard passes: on a database whose
    /// marker is gone it is refused and records no verification.
    /// </summary>
    [Fact]
    public async Task CatalogInspectionRecordsNothingWhenItsGuardRefuses()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        await fixture.MigrateAsync(cancellationToken, legacyCatalogConnectionString: fixture.LegacyReaderBaseConnectionString);
        await fixture.ExecuteTargetAdminAsync("DELETE FROM grimoire_platform.target_database_marker;", cancellationToken);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            TargetServices.CreateGuardedInspectionAsync(
                fixture.TargetSettings(fixture.LegacyReaderBaseConnectionString),
                cancellationToken));

        Assert.Equal(TargetDatabaseRefusalReasons.AdoptedTablesUnmarked, refusal.Reason);
        Assert.Equal(0, await fixture.ScalarTargetAdminAsync<long>(
            "SELECT count(*) FROM grimoire_platform.legacy_catalog_verifications",
            cancellationToken));
    }

    /// <summary>
    /// Runs the web readiness pass that opens the gate. Every test recreates the
    /// database, so <c>citext</c> gets a new OID; the pass that opens the gate is what
    /// reloads the web connection string's cached types, as it does in production.
    /// </summary>
    private async Task OpenWebGateAsync(CancellationToken cancellationToken)
    {
        Assert.Equal(TargetReadinessState.Open, (await CheckWebReadinessAsync(cancellationToken)).State);
    }

    private static async Task<string> CurrentUserAsync(DbContext context, CancellationToken cancellationToken)
    {
        return await context.Database
            .SqlQueryRaw<string>("SELECT current_user::text AS \"Value\"")
            .SingleAsync(cancellationToken);
    }

    private AccountsDbContext CreateWebContext()
    {
        var options = new DbContextOptionsBuilder<AccountsDbContext>();
        AccountsDbContextOptions.Configure(options, fixture.TargetWebConnectionString);
        return new AccountsDbContext(options.Options);
    }

    private async Task<TargetReadinessSnapshot> CheckWebReadinessAsync(CancellationToken cancellationToken)
    {
        await using var services = TargetServices.Create(TargetRuntimeMode.Web, fixture.TargetSettings());
        return await services
            .GetRequiredService<TargetReadinessMonitor>()
            .CheckNowAsync(cancellationToken);
    }

    private static AccountUser NewUser(Guid id, string email, DateTime timestamp)
    {
        return new AccountUser
        {
            Id = id,
            Email = email,
            InsertedAt = timestamp,
            UpdatedAt = timestamp,
            LastLoginAt = timestamp
        };
    }

    private async Task<string> ReadIdentifiersAsync(CancellationToken cancellationToken)
    {
        return await fixture.ScalarTargetAdminAsync<string>(
            """
            SELECT concat_ws(';',
                (SELECT string_agg(id::text, ',' ORDER BY id) FROM public.users),
                (SELECT string_agg(id::text || '>' || user_id::text, ',' ORDER BY id) FROM public.external_identities),
                (SELECT string_agg(id::text || '>' || user_id::text, ',' ORDER BY id) FROM public.users_tokens))
            """,
            cancellationToken);
    }

    private async Task<IReadOnlyList<string>> ReadCredentialsAsync(CancellationToken cancellationToken)
    {
        var rows = await fixture.ScalarTargetAdminAsync<string>(
            """
            SELECT string_agg(purpose || '|' || status || '|' || algorithm || '|' || key_id, E'\n' ORDER BY purpose, key_id)
            FROM grimoire_identity.credentials
            """,
            cancellationToken);
        return rows.Split('\n');
    }

    private static IEnumerable<Exception> Flatten(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
        }
    }
}

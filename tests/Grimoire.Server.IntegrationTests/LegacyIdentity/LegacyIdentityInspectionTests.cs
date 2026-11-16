using System.Collections.Concurrent;
using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.LegacyIdentity;

/// <summary>
/// The <c>inspect-legacy-identity</c> mode on the manifest-shaped fixture database,
/// composed through <see cref="LegacyIdentityInspectionHost"/> exactly as the process
/// runs it.
/// </summary>
[Collection(LegacyIdentityTestGroup.Name)]
public sealed class LegacyIdentityInspectionTests(LegacyIdentityFixture fixture)
{
    internal const string RunnerCategory =
        "Grimoire.Server.Infrastructure.Persistence.LegacyIdentity.LegacyIdentityInspectionRunner";

    private static readonly string[] EventFields =
    [
        "traceId",
        "route",
        "outcome",
        "elapsedMs",
        "manifestVersion",
        "objectClass",
        "connectionIdentity",
        "{OriginalFormat}"
    ];

    private static readonly string[] CountProperties =
    [
        "users",
        "confirmedUsers",
        "administrators",
        "freeTierUsers",
        "premiumTierUsers",
        "nullPasswords",
        "bcryptCost04To09",
        "bcryptCost10To11",
        "bcryptCost12",
        "bcryptCost13To31",
        "otherPasswords",
        "externalIdentities",
        "distinctProviders",
        "duplicateCaseFoldedEmails",
        "duplicateIssuerSubjects"
    ];

    [Fact]
    public async Task MatchingShapeReportsTheManifestAndAggregateCountsInOneEvent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacyIdentityVariant.Matching, cancellationToken);
        var before = await fixture.CaptureSnapshotAsync(cancellationToken);
        var run = BuildHost(fixture.ReaderConnectionString);

        int exitCode;
        using (run.Host)
        {
            exitCode = await LegacyIdentityInspectionHost.RunAsync(run.Host, cancellationToken);
        }

        Assert.Equal(0, exitCode);
        var inspected = Assert.Single(run.Logs.Entries, IsInspected);
        Assert.Equal(LogLevel.Information, inspected.Level);
        Assert.Equal("matched", inspected.Properties["outcome"]);
        Assert.Equal("none", inspected.Properties["objectClass"]);
        Assert.Equal("v1", inspected.Properties["manifestVersion"]);
        Assert.Equal("inspect_legacy_identity", inspected.Properties["route"]);
        Assert.Matches("^[0-9a-f]{64}$", (string)inspected.Properties["connectionIdentity"]!);

        var expectedCounts = new Dictionary<string, long>
        {
            ["users"] = 7,
            ["confirmedUsers"] = 6,
            ["administrators"] = 1,
            ["freeTierUsers"] = 5,
            ["premiumTierUsers"] = 2,
            ["nullPasswords"] = 1,
            ["bcryptCost04To09"] = 1,
            ["bcryptCost10To11"] = 1,
            ["bcryptCost12"] = 1,
            ["bcryptCost13To31"] = 1,
            ["otherPasswords"] = 2,
            ["externalIdentities"] = 3,
            ["distinctProviders"] = 2,
            ["duplicateCaseFoldedEmails"] = 0,
            ["duplicateIssuerSubjects"] = 0
        };
        Assert.Equal(
            expectedCounts,
            CountProperties.ToDictionary(
                static name => name,
                name => Assert.IsType<long>(inspected.Properties[name])));

        Assert.Equal(before, await fixture.CaptureSnapshotAsync(cancellationToken));
    }

    [Theory]
    [InlineData(LegacyIdentityVariant.ExtraColumn, "column")]
    [InlineData(LegacyIdentityVariant.ColumnTypeDrift, "column")]
    [InlineData(LegacyIdentityVariant.PartialIndex, "index")]
    [InlineData(LegacyIdentityVariant.ExpressionIndex, "index")]
    [InlineData(LegacyIdentityVariant.DroppedCheckConstraint, "constraint")]
    [InlineData(LegacyIdentityVariant.ForeignKeyDeleteAction, "constraint")]
    [InlineData(LegacyIdentityVariant.Trigger, "trigger")]
    [InlineData(LegacyIdentityVariant.Rule, "rule")]
    [InlineData(LegacyIdentityVariant.RowSecurityPolicy, "policy")]
    [InlineData(LegacyIdentityVariant.RowSecurityEnabled, "table")]
    [InlineData(LegacyIdentityVariant.MissingTable, "table")]
    public async Task MismatchedShapeReportsOnlyItsObjectClassAndChangesNothing(
        LegacyIdentityVariant variant,
        string expectedObjectClass)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(variant, cancellationToken);
        var before = await fixture.CaptureSnapshotAsync(cancellationToken);
        var run = BuildHost(fixture.ReaderConnectionString);

        int exitCode;
        using (run.Host)
        {
            exitCode = await LegacyIdentityInspectionHost.RunAsync(run.Host, cancellationToken);
        }

        Assert.Equal(LegacyIdentityInspectionHost.MismatchExitCode, exitCode);
        var inspected = Assert.Single(run.Logs.Entries, IsInspected);
        Assert.Equal(LogLevel.Warning, inspected.Level);
        Assert.Equal("mismatched", inspected.Properties["outcome"]);
        Assert.Equal(expectedObjectClass, inspected.Properties["objectClass"]);
        Assert.All(CountProperties, name => Assert.Null(inspected.Properties[name]));
        AssertRedacted(run.Logs);

        Assert.Equal(before, await fixture.CaptureSnapshotAsync(cancellationToken));
    }

    [Fact]
    public async Task InspectionRunsInOneReadOnlyRepeatableReadTransactionThatWritesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacyIdentityVariant.Matching, cancellationToken);
        var before = await fixture.CaptureSnapshotAsync(cancellationToken);

        // The administrator credential can write; the hardening alone must stop it.
        await using var provider = LegacyIdentityInspectionConnectionProvider.Create(
            fixture.AdminConnectionString);
        var dataSource = provider.GetRequiredDataSource();
        var settings = new NpgsqlConnectionStringBuilder(dataSource.ConnectionString);
        Assert.Equal(LegacyReadOnlyConnection.RequiredOptions, settings.Options);
        Assert.Equal(LegacyIdentityInspectionConnectionProvider.ApplicationName, settings.ApplicationName);
        Assert.False(settings.IncludeErrorDetail);
        Assert.False(settings.LogParameters);
        Assert.False(settings.Multiplexing);

        await using (var session = await ReadOnlyTransactionSession.BeginAsync(
            dataSource,
            cancellationToken))
        {
            Assert.Equal("on", await ShowAsync(session, "transaction_read_only", cancellationToken));
            Assert.Equal(
                "repeatable read",
                await ShowAsync(session, "transaction_isolation", cancellationToken));

            var comparison = await LegacyIdentityShape.CompareAsync(session.Reader, cancellationToken);
            Assert.True(comparison.Matches);
            Assert.Equal(LegacyIdentityShape.ExpectedFingerprint, comparison.ObservedFingerprint);
            await LegacyIdentityInventory.ReadAsync(session.Reader, cancellationToken);

            // No transaction ID was ever assigned, so the transaction wrote nothing.
            Assert.True(await session.Reader.QuerySingleAsync(
                "SELECT pg_catalog.txid_current_if_assigned() IS NULL",
                static row => row.GetBoolean(0),
                cancellationToken));
        }

        // A write that bypasses the policy still meets the server's read-only transaction.
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken))
        await using (var transaction = await connection.BeginTransactionAsync(
            System.Data.IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            await using var command = new NpgsqlCommand(
                "UPDATE public.users SET is_admin = true",
                connection,
                transaction);
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                command.ExecuteNonQueryAsync(cancellationToken));
            Assert.Equal(PostgresErrorCodes.ReadOnlySqlTransaction, exception.SqlState);
        }

        Assert.Equal(before, await fixture.CaptureSnapshotAsync(cancellationToken));
    }

    [Theory]
    [InlineData("UPDATE public.users SET is_admin = true")]
    [InlineData("DELETE FROM public.external_identities")]
    [InlineData("INSERT INTO public.schema_migrations (version) VALUES (1)")]
    [InlineData("TRUNCATE public.users_tokens")]
    [InlineData("ALTER TABLE public.users ADD COLUMN forbidden text")]
    [InlineData("SELECT 1; DELETE FROM public.users_tokens")]
    [InlineData("WITH removed AS (DELETE FROM public.users_tokens RETURNING id) SELECT count(*) FROM removed")]
    [InlineData("SELECT * INTO public.copied_users FROM public.users")]
    [InlineData("SELECT id FROM public.users FOR UPDATE")]
    public async Task PolicyRefusesAWriteBeforeItReachesTheDatabase(string statement)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacyIdentityVariant.Matching, cancellationToken);
        var before = await fixture.CaptureSnapshotAsync(cancellationToken);

        // A plain administrator session would accept every statement, so only the
        // client-side policy can stop it, and it must do so without contacting the server.
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        var executor = new ReadOnlyStatementExecutor(connection, transaction: null);

        await Assert.ThrowsAsync<ReadOnlyCommandRejectedException>(() =>
            executor.QueryAsync(statement, null, static row => row.GetValue(0), cancellationToken));

        Assert.Equal(before, await fixture.CaptureSnapshotAsync(cancellationToken));
    }

    [Fact]
    public async Task RunsWithNoPlatformConnectionAndNeverLooksOneUp()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacyIdentityVariant.Matching, cancellationToken);
        var run = BuildHost(fixture.ReaderConnectionString, platformConnection: null);

        int exitCode;
        using (run.Host)
        {
            Assert.Null(run.Host.Services.GetService<IDbContextFactory<PlatformDbContext>>());
            Assert.Null(run.Host.Services.GetService<PlatformDbContext>());
            exitCode = await LegacyIdentityInspectionHost.RunAsync(run.Host, cancellationToken);
        }

        Assert.Equal(0, exitCode);
        Assert.Single(run.Logs.Entries, IsInspected);
        Assert.Contains(
            $"ConnectionStrings:{PersistenceConfiguration.LegacyIdentityInspectionConnectionName}",
            run.LookedUpKeys,
            StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            run.LookedUpKeys,
            static key => key.StartsWith(
                $"ConnectionStrings:{PersistenceConfiguration.PlatformConnectionName}",
                StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task MissingInspectionConnectionFailsBeforeOpeningAnything()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var run = BuildHost(inspectionConnection: null);

        using (run.Host)
        {
            var exception = await Assert.ThrowsAsync<MissingConnectionStringException>(() =>
                LegacyIdentityInspectionHost.RunAsync(run.Host, cancellationToken));
            Assert.Equal(
                PersistenceConfiguration.LegacyIdentityInspectionConnectionName,
                exception.ConnectionName);
        }

        Assert.DoesNotContain(run.Logs.Entries, IsInspected);
    }

    [Fact]
    public void CallerSuppliedPostgreSqlOptionsAreRefused()
    {
        var connection = new NpgsqlConnectionStringBuilder(fixture.ReaderConnectionString)
        {
            Options = "-c default_transaction_read_only=off"
        };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            LegacyIdentityInspectionConnectionProvider.Create(connection.ConnectionString));

        Assert.Contains(
            "ConnectionStrings:LegacyIdentityInspection must not supply PostgreSQL Options",
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task InspectionLogsCarryNoSecretAndOnlyTheDeclaredFields()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacyIdentityVariant.Matching, cancellationToken);
        var run = BuildHost(fixture.ReaderConnectionString);

        using (run.Host)
        {
            await LegacyIdentityInspectionHost.RunAsync(run.Host, cancellationToken);
        }

        AssertRedacted(run.Logs);
        var inspected = Assert.Single(run.Logs.Entries, IsInspected);
        Assert.Null(inspected.Exception);
        Assert.Equal(
            EventFields.Concat(CountProperties).Order(StringComparer.Ordinal),
            inspected.Properties.Keys.Order(StringComparer.Ordinal));
    }

    internal static bool IsInspected(CapturedLogEntry entry)
    {
        return entry.Category == RunnerCategory &&
               entry.EventId.Id == 1310 &&
               entry.EventId.Name == "LegacyIdentityInspected";
    }

    private void AssertRedacted(TestLogCollectorProvider logs)
    {
        foreach (var entry in logs.Entries)
        {
            foreach (var secret in LegacyIdentityFixture.Secrets)
            {
                Assert.DoesNotContain(secret, entry.SearchableText, StringComparison.OrdinalIgnoreCase);
            }

            Assert.DoesNotContain("Password=", entry.SearchableText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(
                LegacyIdentityFixture.Database,
                entry.SearchableText,
                StringComparison.Ordinal);
        }

        Assert.DoesNotContain(fixture.ReaderConnectionString, string.Join('\n', logs.Entries.Select(
            static entry => entry.SearchableText)), StringComparison.Ordinal);
    }

    private static async Task<string> ShowAsync(
        ReadOnlyTransactionSession session,
        string setting,
        CancellationToken cancellationToken)
    {
        return await session.Reader.QuerySingleAsync(
            $"SHOW {setting}",
            static row => row.GetString(0),
            cancellationToken);
    }

    private static InspectionRun BuildHost(
        string? inspectionConnection,
        string? platformConnection = null)
    {
        var builder = LegacyIdentityInspectionHost.CreateBuilder([]);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:LegacyIdentityInspection"] = inspectionConnection,
            ["ConnectionStrings:Platform"] = platformConnection
        });
        var recorder = new KeyRecordingConfigurationSource();
        ((IConfigurationBuilder)builder.Configuration).Add(recorder);

        var logs = new TestLogCollectorProvider();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);

        return new InspectionRun(builder.Build(), logs, recorder.Keys);
    }

    private sealed record InspectionRun(
        IHost Host,
        TestLogCollectorProvider Logs,
        ConcurrentQueue<string> LookedUpKeys);

    /// <summary>
    /// Added last, so configuration consults it first for every key lookup; it records
    /// the key and defers to the real providers.
    /// </summary>
    private sealed class KeyRecordingConfigurationSource : IConfigurationSource
    {
        public ConcurrentQueue<string> Keys { get; } = new();

        public IConfigurationProvider Build(IConfigurationBuilder builder)
        {
            return new KeyRecordingConfigurationProvider(Keys);
        }
    }

    private sealed class KeyRecordingConfigurationProvider(ConcurrentQueue<string> keys) :
        ConfigurationProvider
    {
        public override bool TryGet(string key, out string? value)
        {
            keys.Enqueue(key);
            value = null;
            return false;
        }
    }
}

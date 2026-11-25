using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Analytics.Persistence.AnalyticsPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Analytics.Persistence;

/// <summary>
/// The Analytics context and the per-owner capture lock against a real PostgreSQL 16 server:
/// the context binds to the runtime mode's connection and maps every column of the three
/// tables, and the lock serializes one owner's captures without blocking another owner or a
/// collection mutation.
/// </summary>
[Collection(AnalyticsPersistencePostgreSqlTestGroup.Name)]
public sealed class AnalyticsContextAndLockPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid OtherOwner = Guid.Parse("a0000000-0000-4000-8000-000000000002");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>The context binds to the migration role in <c>migrate</c> and to the web role otherwise.</summary>
    [Theory]
    [InlineData(RuntimeMode.Migrate, PostgreSqlFixture.MigratorRole)]
    [InlineData(RuntimeMode.PromoteAdmin, PostgreSqlFixture.WebRole)]
    public async Task TheContextBindsToTheRuntimeModesConnection(RuntimeMode mode, string role)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var services = CreateServices(fixture, mode);
        await using var context = await services.GetRequiredService<IDbContextFactory<AnalyticsDbContext>>()
            .CreateDbContextAsync(Cancellation);

        var user = await context.Database.SqlQueryRaw<string>("SELECT current_user::text AS \"Value\"").SingleAsync(Cancellation);

        Assert.Equal(role, user);
    }

    /// <summary>
    /// Behind the verified marker, the web role writes and reads every mapped column of the
    /// three tables through the context, and the stored values come back unchanged.
    /// </summary>
    [Fact]
    public async Task TheWebRoleRoundTripsEveryMappedColumn()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync(
            $"INSERT INTO public.users (id, email, confirmed_at, inserted_at, updated_at) VALUES ('{Owner}', 'analytics-owner@example.test', now(), now(), now());",
            Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);
        var contexts = guarded.GetRequiredService<IDbContextFactory<AnalyticsDbContext>>();
        var at = new DateTime(2026, 11, 20, 10, 5, 0, DateTimeKind.Unspecified);
        var snapshot = new SnapshotRow
        {
            Id = Snapshot,
            SnapshotDate = new DateOnly(2026, 11, 20),
            CaptureSource = "collection_update",
            TotalValueUsd = 12.3400m,
            TotalCopies = 5,
            UniqueCards = 2,
            PricedGroups = 1,
            MissingFinishGroups = 0,
            MissingPriceGroups = 1,
            UserId = Owner,
            InsertedAt = at,
            UpdatedAt = at
        };
        var position = new SnapshotPositionRow
        {
            Id = Guid.Parse("a2000000-0000-4000-8000-000000000001"),
            PositionKey = new string('c', 64),
            Game = "mtg",
            Name = SentinelName,
            SetCode = "lea",
            CollectorNumber = "161",
            CatalogPrintId = Guid.Parse("a3000000-0000-4000-8000-000000000001"),
            Finish = "nonfoil",
            Condition = "near_mint",
            Notes = SentinelNotes,
            CopyCount = 4,
            ValuationStatus = "priced",
            UnitPriceUsd = 3.0850m,
            EstimatedValueUsd = 12.3400m,
            SnapshotId = Snapshot,
            InsertedAt = at
        };
        var productEvent = new ProductEventRow
        {
            Id = Guid.Parse("a4000000-0000-4000-8000-000000000001"),
            EventName = "collection_card_created",
            Surface = "card_form",
            DeviceClass = "desktop",
            AcquisitionContext = "single_card",
            ValueIntent = null,
            Metadata = """{"quantity": 4}""",
            UserId = Owner,
            InsertedAt = at
        };

        await using (var context = await contexts.CreateDbContextAsync(Cancellation))
        {
            context.Snapshots.Add(snapshot);
            context.SnapshotPositions.Add(position);
            context.ProductEvents.Add(productEvent);
            await context.SaveChangesAsync(Cancellation);
        }

        await using (var context = await contexts.CreateDbContextAsync(Cancellation))
        {
            var storedSnapshot = await context.Snapshots.SingleAsync(Cancellation);
            var storedPosition = await context.SnapshotPositions.SingleAsync(Cancellation);
            var storedEvent = await context.ProductEvents.SingleAsync(Cancellation);
            Assert.Equivalent(snapshot, storedSnapshot, strict: true);
            Assert.Equal("12.3400", storedSnapshot.TotalValueUsd.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equivalent(position, storedPosition, strict: true);
            Assert.Equal("3.0850", storedPosition.UnitPriceUsd!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equivalent(productEvent, storedEvent, strict: true);
        }
    }

    [Fact]
    public async Task TheOwnerLockNeedsAnOpenTransaction()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);
        await using var context = await guarded.GetRequiredService<IDbContextFactory<AnalyticsDbContext>>()
            .CreateDbContextAsync(Cancellation);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => AnalyticsLocks.AcquireOwnerAsync(context, Owner, Cancellation));
    }

    /// <summary>
    /// While one transaction holds an owner's lock, the same owner's lock is unavailable to
    /// another session until the holder ends, and another owner's lock and the same owner's
    /// collection lock stay available.
    /// </summary>
    [Fact]
    public async Task TheOwnerLockSerializesOneOwnerOnly()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);
        await using var context = await guarded.GetRequiredService<IDbContextFactory<AnalyticsDbContext>>()
            .CreateDbContextAsync(Cancellation);
        Assert.NotEqual(CollectionLocks.Namespace, AnalyticsLocks.Namespace);

        await using (var transaction = await context.Database.BeginTransactionAsync(Cancellation))
        {
            await AnalyticsLocks.AcquireOwnerAsync(context, Owner, Cancellation);

            Assert.False(await TryLockAsync(AnalyticsLocks.Namespace, Owner));
            Assert.True(await TryLockAsync(AnalyticsLocks.Namespace, OtherOwner));
            Assert.True(await TryLockAsync(CollectionLocks.Namespace, Owner));
            Assert.Equal(
                1L,
                await fixture.ScalarAdminAsync<long>(
                    $"SELECT count(*) FROM pg_catalog.pg_locks WHERE locktype = 'advisory' AND granted AND classid = {AnalyticsLocks.Namespace} AND objsubid = 2",
                    Cancellation));

            await transaction.RollbackAsync(Cancellation);
        }

        Assert.True(await TryLockAsync(AnalyticsLocks.Namespace, Owner));
    }

    /// <summary>Tries the two-integer lock for <paramref name="owner"/> in its own short transaction.</summary>
    private async Task<bool> TryLockAsync(int lockNamespace, Guid owner)
    {
        await using var connection = new NpgsqlConnection(fixture.WebConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var transaction = await connection.BeginTransactionAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            "SELECT pg_catalog.pg_try_advisory_xact_lock(@namespace, pg_catalog.hashtext(@owner::text))",
            connection,
            transaction);
        command.Parameters.AddWithValue("namespace", lockNamespace);
        command.Parameters.AddWithValue("owner", owner);
        var acquired = (bool)(await command.ExecuteScalarAsync(Cancellation))!;
        await transaction.RollbackAsync(Cancellation);
        return acquired;
    }
}

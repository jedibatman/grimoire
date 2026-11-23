using System.Text.Json;
using System.Text.RegularExpressions;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using static Grimoire.Server.IntegrationTests.Collection.CollectionTestDatabase;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// The collection mutation service against PostgreSQL 16 (migrate-collection design
/// Decisions 4 and 5): create, update, and delete semantics, statement ownership scoping,
/// serialization under concurrency, rollback at every fault point, the bounded deadlock and
/// re-verification retry, the foreign-key backstops, and observers after commit.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionMutationPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Transport = TargetDiagnosticEvents.CollectionBrowserTransport;
    private const string Locale = DisplayLocales.EnglishUnitedStates;

    private static readonly DateTime Now = new(2026, 11, 20, 12, 34, 56);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Create.

    [Fact]
    public async Task CreateInsertsOneRowPerCopyAndReturnsTheGroupUnderTheLowestNewId()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();

        var first = Assert.IsType<CollectionMutationOutcome.Succeeded>(await service.CreateAsync(
            owner, Json("""{"game":"pokemon","name":"Pika","quantity":3,"finish":"foil"}"""), Transport, Locale, Cancellation));
        var copies = await database.CopiesAsync(Cancellation, owner);

        Assert.Equal(3, copies.Count);
        Assert.All(copies, copy => Assert.Equal((1, Now, Now), (copy.Quantity, copy.InsertedAt, copy.UpdatedAt)));
        Assert.Equal(copies.Select(static copy => copy.Id.ToString()).Min(StringComparer.Ordinal), first.Card.Id.ToString());
        Assert.Equal((3, 3), (first.Card.CopyCount, first.Card.Quantity));

        var second = Assert.IsType<CollectionMutationOutcome.Succeeded>(await service.CreateAsync(
            owner, Json("""{"game":"pokemon","name":"Pika","quantity":"2","finish":"foil"}"""), Transport, Locale, Cancellation));
        var added = (await database.CopiesAsync(Cancellation, owner)).Select(static copy => copy.Id).Except(copies.Select(static copy => copy.Id)).ToList();

        Assert.Equal(5, second.Card.CopyCount);
        Assert.Equal(added.Select(static id => id.ToString()).Min(StringComparer.Ordinal), second.Card.Id.ToString());
        Assert.Equal(2, database.EventCount(1710));
    }

    [Fact]
    public async Task CreateWithAPrintTakesItsIdentityAndValuation()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);

        var created = Assert.IsType<CollectionMutationOutcome.Succeeded>(await database.Mutations().CreateAsync(
            owner,
            Json($$"""{"catalog_print_id":" {{P1.ToString().ToUpperInvariant()}} ","name":"Other","game":"pokemon","quantity":2,"finish":"foil","condition":"mint"}"""),
            Transport,
            Locale,
            Cancellation)).Card;

        Assert.Equal((P1, CollectionGame.Mtg, "Lightning Bolt", "LDG", "161"), (created.CatalogPrintId!.Value, created.Game, created.Name, created.SetCode, created.CollectorNumber));
        Assert.Equal(CollectionValuationStatus.Priced, created.ValuationStatus);
        Assert.Equal(3.00m, created.UnitPriceUsd);
        Assert.Equal(6.6000m, created.EstimatedValueUsd);
        Assert.NotNull(created.EstimatedValueUsdDisplay);
    }

    [Fact]
    public async Task AnInvalidCreateWritesNothing()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);

        var invalid = Assert.IsType<CollectionMutationOutcome.Invalid>(await database.Mutations().CreateAsync(
            owner, Json($$"""{"catalog_print_id":"{{P2}}","quantity":1,"finish":"foil"}"""), Transport, Locale, Cancellation));
        var unknown = Assert.IsType<CollectionMutationOutcome.Invalid>(await database.Mutations().CreateAsync(
            owner, Json($$"""{"catalog_print_id":"{{Guid.NewGuid()}}","quantity":1,"finish":"nonfoil"}"""), Transport, Locale, Cancellation));

        Assert.Equal(["is not available for the selected print"], invalid.Errors["finish"]);
        Assert.Equal(["does not reference a known catalog print"], unknown.Errors["catalog_print_id"]);
        Assert.Empty(await database.CopiesAsync(Cancellation));
        Assert.Equal(2, database.EventCount(1711));
    }

    /// <summary>More than 5,000 copies is refused on create and on update, writing nothing.</summary>
    [Fact]
    public async Task AnExcessiveQuantityIsRefusedAndWritesNothing()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        var before = await database.CopiesAsync(Cancellation);
        var service = database.Mutations();

        var create = Assert.IsType<CollectionMutationOutcome.Invalid>(await service.CreateAsync(
            owner, Json($$"""{"catalog_print_id":"{{P1}}","quantity":5001,"finish":"nonfoil"}"""), Transport, Locale, Cancellation));
        var update = Assert.IsType<CollectionMutationOutcome.Invalid>(await service.UpdateAsync(
            owner, ids[0], Json("""{"quantity":5001}"""), Transport, Locale, Cancellation));

        Assert.Equal(["quantity"], create.Errors.Keys);
        Assert.Equal(["must be less than or equal to 5000"], create.Errors["quantity"]);
        Assert.Equal(["quantity"], update.Errors.Keys);
        Assert.Equal(["must be less than or equal to 5000"], update.Errors["quantity"]);
        Assert.Equal(before, await database.CopiesAsync(Cancellation));
        Assert.Equal(0, database.EventCount(1710));
    }

    // Update.

    [Fact]
    public async Task UpdateKeepsTheAddressedCopyAndTheOldestOthersThenGrows()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 5, Cancellation, printId: P1);
        var service = database.Mutations();

        var shrunk = Assert.IsType<CollectionMutationOutcome.Succeeded>(await service.UpdateAsync(
            owner, ids[3], Json("""{"quantity":3,"notes":" kept "}"""), Transport, Locale, Cancellation)).Card;
        var afterShrink = await database.CopiesAsync(Cancellation, owner);

        Assert.Equal(ids[3], shrunk.Id);
        Assert.Equal(3, shrunk.CopyCount);
        Assert.Equal([ids[0], ids[1], ids[3]], afterShrink.Select(static copy => copy.Id));
        Assert.All(afterShrink, copy => Assert.Equal(("kept", Now), (copy.Notes, copy.UpdatedAt)));
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 3), afterShrink[2].InsertedAt);

        var grown = Assert.IsType<CollectionMutationOutcome.Succeeded>(await service.UpdateAsync(
            owner, ids[0], Json("""{"quantity":6}"""), Transport, Locale, Cancellation)).Card;
        var afterGrow = await database.CopiesAsync(Cancellation, owner);

        Assert.Equal((ids[0], 6), (grown.Id, grown.CopyCount));
        Assert.Equal(6, afterGrow.Count);
        Assert.All(afterGrow, copy => Assert.Equal(("kept", P1, "Lightning Bolt"), (copy.Notes, copy.CatalogPrintId!.Value, copy.Name)));
    }

    /// <summary>An update with no field rewrites <c>updated_at</c> and re-derives the catalog identity.</summary>
    [Fact]
    public async Task UpdateWithNoFieldRederivesIdentity()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, name: "stale name", setCode: "OLD", printId: P1);

        var updated = Assert.IsType<CollectionMutationOutcome.Succeeded>(await database.Mutations().UpdateAsync(
            owner, ids[1], Json("{}"), Transport, Locale, Cancellation)).Card;

        Assert.Equal(("Lightning Bolt", "LDG", 2), (updated.Name, updated.SetCode, updated.CopyCount));
        Assert.All(await database.CopiesAsync(Cancellation, owner), copy => Assert.Equal(("Lightning Bolt", Now), (copy.Name, copy.UpdatedAt)));
    }

    [Fact]
    public async Task UpdateDecidesOwnershipBeforeTheCardType()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        var theirs = await database.InsertCopiesAsync(other, 1, Cancellation, printId: P1);
        var mine = await database.InsertCopiesAsync(owner, 1, Cancellation, printId: P1);
        var service = database.Mutations();

        Assert.IsType<CollectionMutationOutcome.NotFound>(await service.UpdateAsync(owner, theirs[0], Json("[]"), Transport, Locale, Cancellation));
        Assert.IsType<CollectionMutationOutcome.NotFound>(await service.UpdateAsync(owner, Guid.NewGuid(), Json("{}"), Transport, Locale, Cancellation));
        Assert.IsType<CollectionMutationOutcome.MalformedCard>(await service.UpdateAsync(owner, mine[0], Json("null"), Transport, Locale, Cancellation));
        Assert.IsType<CollectionMutationOutcome.NotFound>(await service.UpdateAsync(owner, theirs[0], Json("""{"quantity":4}"""), Transport, Locale, Cancellation));
        Assert.Single(await database.CopiesAsync(Cancellation, other));
    }

    // Delete.

    [Fact]
    public async Task DeleteRemovesTheWholeGroupAndOnlyIt()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        var group = await database.InsertCopiesAsync(owner, 3, Cancellation, printId: P1);
        var foil = await database.InsertCopiesAsync(owner, 1, Cancellation, printId: P1, finish: "foil");
        var theirs = await database.InsertCopiesAsync(other, 2, Cancellation, printId: P1);
        var service = database.Mutations();

        Assert.IsType<CollectionMutationOutcome.NotFound>(await service.DeleteAsync(owner, theirs[0], Transport, Cancellation));
        Assert.IsType<CollectionMutationOutcome.Deleted>(await service.DeleteAsync(owner, group[1], Transport, Cancellation));
        Assert.IsType<CollectionMutationOutcome.NotFound>(await service.DeleteAsync(owner, group[1], Transport, Cancellation));

        Assert.Equal(foil, (await database.CopiesAsync(Cancellation, owner)).Select(static copy => copy.Id));
        Assert.Equal(theirs, (await database.CopiesAsync(Cancellation, other)).Select(static copy => copy.Id));
    }

    // Ownership scoping.

    /// <summary>Every collection statement binds the owner: reads, locks, and writes.</summary>
    [Fact]
    public async Task EveryCollectionStatementIsOwnerScoped()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();
        database.ClearStatements();

        var created = Assert.IsType<CollectionMutationOutcome.Succeeded>(await service.CreateAsync(
            owner, Json($$"""{"catalog_print_id":"{{P1}}","quantity":3,"finish":"nonfoil"}"""), Transport, Locale, Cancellation)).Card;
        await service.UpdateAsync(owner, created.Id, Json("""{"quantity":1}"""), Transport, Locale, Cancellation);
        await service.UpdateAsync(owner, created.Id, Json("""{"quantity":2,"condition":"damaged"}"""), Transport, Locale, Cancellation);
        await database.Reads().ListAsync(owner, CollectionSort.ValueDesc, Locale, Cancellation);
        await database.Reads().GetAsync(owner, created.Id, Locale, Cancellation);
        await database.Reader().ReadAsync(owner, Cancellation);
        await database.Counts().GetOwnedCopyCountsAsync(owner, [OracleA], Cancellation);
        await service.DeleteAsync(owner, created.Id, Transport, Cancellation);

        var statements = database.Statements;
        Assert.Contains(statements, static sql => sql.Contains("INSERT INTO public.cards", StringComparison.Ordinal));
        Assert.Contains(statements, static sql => sql.Contains("UPDATE public.cards", StringComparison.Ordinal));
        Assert.Contains(statements, static sql => sql.Contains("DELETE FROM public.cards", StringComparison.Ordinal));
        Assert.Contains(statements, static sql => sql.Contains("FOR UPDATE", StringComparison.Ordinal));
        Assert.All(statements, AssertOwnerScoped);
    }

    /// <summary>
    /// Each statement that reads or writes <c>public.cards</c> filters every reference to it
    /// (by alias, or unqualified when it has none) on <c>user_id = @owner</c>, so a self-join
    /// cannot drop one side's predicate; an insert writes <c>@owner</c>; a statement with no
    /// reference is the owner lock.
    /// </summary>
    [Fact]
    public void TheOwnerScopeCheckRequiresAPredicatePerReference()
    {
        AssertOwnerScoped(CollectionSql.GroupOfCopySql);
        AssertOwnerScoped(CollectionSql.UpdateCopiesSql);

        Assert.ThrowsAny<Exception>(() => AssertOwnerScoped(
            CollectionSql.GroupOfCopySql.Replace("WHERE c.user_id = @owner\n  AND ", "WHERE ", StringComparison.Ordinal)));
        Assert.ThrowsAny<Exception>(() => AssertOwnerScoped(
            CollectionSql.GroupOfCopySql.Replace(" AND a.user_id = @owner", "", StringComparison.Ordinal)));
        Assert.ThrowsAny<Exception>(() => AssertOwnerScoped(
            CollectionSql.UpdateCopiesSql.Replace(" AND user_id = @owner", "", StringComparison.Ordinal)));
    }

    private static readonly Regex CardsReference = new(
        @"\b(?<verb>FROM|JOIN|UPDATE|INTO)\s+public\.cards\b(?:\s+AS\s+(?<alias>\w+))?",
        RegexOptions.CultureInvariant);

    private static readonly Regex OwnerPredicate = new(
        @"\b(?:WHERE|AND|ON)\s+(?:(?<alias>\w+)\.)?user_id = @owner\b",
        RegexOptions.CultureInvariant);

    private static void AssertOwnerScoped(string sql)
    {
        var references = CardsReference.Matches(sql);
        if (references.Count == 0)
        {
            Assert.Contains("pg_advisory_xact_lock(@namespace, pg_catalog.hashtext(@owner::text))", sql, StringComparison.Ordinal);
            return;
        }

        var predicates = OwnerPredicate.Matches(sql)
            .GroupBy(static match => match.Groups["alias"].Value, StringComparer.Ordinal)
            .ToDictionary(static group => group.Key, static group => group.Count(), StringComparer.Ordinal);
        foreach (var reference in references
                     .Where(static match => match.Groups["verb"].Value != "INTO")
                     .GroupBy(static match => match.Groups["alias"].Value, StringComparer.Ordinal))
        {
            Assert.True(
                predicates.GetValueOrDefault(reference.Key) >= reference.Count(),
                $"public.cards{(reference.Key.Length == 0 ? "" : " AS " + reference.Key)} lacks user_id = @owner: {sql}");
        }

        if (references.Any(static match => match.Groups["verb"].Value == "INTO"))
        {
            Assert.Contains("@owner, @now, @now", sql, StringComparison.Ordinal);
        }
    }

    // Concurrency.

    [Fact]
    public async Task FiftyParallelIdenticalCreatesYieldTheExactCopyTotal()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var service = database.Mutations();

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Background(() => service.CreateAsync(
            owner, Json($$"""{"catalog_print_id":"{{P1}}","quantity":2,"finish":"nonfoil"}"""), Transport, Locale, Cancellation))));

        Assert.All(outcomes, static outcome => Assert.IsType<CollectionMutationOutcome.Succeeded>(outcome));
        Assert.Equal(100, (await database.CopiesAsync(Cancellation, owner)).Count);
        var group = Assert.Single((await database.Reads().ListAsync(owner, CollectionSort.NameIdentity, Locale, Cancellation)).Cards);
        Assert.Equal(100, group.CopyCount);
        // Serialized by the owner lock, the k-th create to commit sees exactly 2k copies.
        Assert.Equal(
            Enumerable.Range(1, 50).Select(static step => 2 * step),
            outcomes.Select(static outcome => ((CollectionMutationOutcome.Succeeded)outcome).Card.CopyCount).Order());
    }

    [Fact]
    public async Task ConcurrentUpdatesOfOneGroupEqualASequentialOrder()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 3, Cancellation, printId: P1);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterRowsLocked);
        var service = database.Mutations();

        var first = Background(() => service.UpdateAsync(owner, ids[0], Json("""{"quantity":5}"""), Transport, Locale, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        var second = Background(() => service.UpdateAsync(owner, ids[0], Json("""{"quantity":1}"""), Transport, Locale, Cancellation));
        // The second waits on the owner lock, not on the first's row locks.
        await database.WaitForOwnerLockWaitersAsync(1, Cancellation);
        Assert.False(second.IsCompleted);
        gate.Open();

        // Each update answers its own resulting group, and the stored group is the second's.
        Assert.Equal(5, Assert.IsType<CollectionMutationOutcome.Succeeded>(await first).Card.CopyCount);
        Assert.Equal(1, Assert.IsType<CollectionMutationOutcome.Succeeded>(await second).Card.CopyCount);
        Assert.Equal([ids[0]], (await database.CopiesAsync(Cancellation, owner)).Select(static copy => copy.Id));
    }

    [Fact]
    public async Task UpdateRacingDeleteEndsInOneSerialOrder()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterRowsLocked);
        var service = database.Mutations();

        var update = Background(() => service.UpdateAsync(owner, ids[1], Json("""{"quantity":4}"""), Transport, Locale, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        var delete = Background(() => service.DeleteAsync(owner, ids[1], Transport, Cancellation));
        await Task.Delay(200, Cancellation);
        Assert.False(delete.IsCompleted);
        gate.Open();

        Assert.Equal(4, Assert.IsType<CollectionMutationOutcome.Succeeded>(await update).Card.CopyCount);
        Assert.IsType<CollectionMutationOutcome.Deleted>(await delete);
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
    }

    /// <summary>
    /// The delete locks first: the update waits on the owner lock, then finds the addressed
    /// copy gone and answers not found, writing nothing.
    /// </summary>
    [Fact]
    public async Task DeleteRacingUpdateEndsInOneSerialOrder()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterRowsLocked);
        var service = database.Mutations();

        var delete = Background(() => service.DeleteAsync(owner, ids[1], Transport, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        var update = Background(() => service.UpdateAsync(owner, ids[1], Json("""{"quantity":4}"""), Transport, Locale, Cancellation));
        await database.WaitForOwnerLockWaitersAsync(1, Cancellation);
        Assert.False(update.IsCompleted);
        gate.Open();

        Assert.IsType<CollectionMutationOutcome.Deleted>(await delete);
        Assert.IsType<CollectionMutationOutcome.NotFound>(await update);
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
        Assert.Equal(1, database.EventCount(1710));
        Assert.Equal(1, database.EventCount(1715));
    }

    // Fault injection and retry.

    [Theory]
    [InlineData(nameof(CollectionFaultPoint.AfterOwnerLock))]
    [InlineData(nameof(CollectionFaultPoint.AfterPrintResolved))]
    [InlineData(nameof(CollectionFaultPoint.AfterRowsLocked))]
    [InlineData(nameof(CollectionFaultPoint.AfterUpdate))]
    [InlineData(nameof(CollectionFaultPoint.AfterDelete))]
    [InlineData(nameof(CollectionFaultPoint.AfterInsert))]
    [InlineData(nameof(CollectionFaultPoint.BeforeCommit))]
    public async Task AFailureAtAnyPointLeavesTheGroupUnchanged(string pointName)
    {
        var point = Enum.Parse<CollectionFaultPoint>(pointName);
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 3, Cancellation, printId: P1);
        var before = await database.CopiesAsync(Cancellation);
        var observer = new RecordingObserver();
        database.Observers.Add(observer);
        var service = database.Mutations();

        database.Faults.Throw(point, 1, new InvalidOperationException("injected"));
        // A shrink reaches the update and the delete; a growth reaches the insert.
        var quantity = point is CollectionFaultPoint.AfterInsert ? 4 : 2;
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.UpdateAsync(
            owner, ids[2], Json($$"""{"quantity":{{quantity}},"notes":"changed"}"""), Transport, Locale, Cancellation));
        if (point is CollectionFaultPoint.AfterOwnerLock or CollectionFaultPoint.AfterPrintResolved or CollectionFaultPoint.AfterInsert or CollectionFaultPoint.BeforeCommit)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(
                owner, Json($$"""{"catalog_print_id":"{{P1}}","quantity":1,"finish":"nonfoil"}"""), Transport, Locale, Cancellation));
        }

        Assert.Equal(before, await database.CopiesAsync(Cancellation));
        Assert.Empty(observer.Calls);
    }

    [Fact]
    public async Task OneDeadlockIsRetriedExactlyOnce()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        database.Faults.Throw(CollectionFaultPoint.AfterUpdate, 1, ScriptedFaults.Deadlock());

        var updated = Assert.IsType<CollectionMutationOutcome.Succeeded>(await database.Mutations().UpdateAsync(
            owner, ids[0], Json("""{"quantity":3}"""), Transport, Locale, Cancellation));

        Assert.Equal(3, updated.Card.CopyCount);
        Assert.Equal(1, database.EventCount(1713));
        Assert.Equal(0, database.EventCount(1714));
        Assert.Equal("deadlock", Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1713).Properties["reason"]);
    }

    [Fact]
    public async Task ASecondDeadlockIsAConflictWithNothingWritten()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        var before = await database.CopiesAsync(Cancellation);
        database.Faults.Throw(CollectionFaultPoint.AfterUpdate, 1, ScriptedFaults.Deadlock());
        database.Faults.Throw(CollectionFaultPoint.AfterInsert, 2, ScriptedFaults.Deadlock());

        Assert.IsType<CollectionMutationOutcome.Conflict>(await database.Mutations().UpdateAsync(
            owner, ids[0], Json("""{"quantity":3}"""), Transport, Locale, Cancellation));
        database.Faults.Throw(CollectionFaultPoint.AfterInsert, 1, ScriptedFaults.Deadlock());
        database.Faults.Throw(CollectionFaultPoint.AfterInsert, 2, ScriptedFaults.Deadlock());
        Assert.IsType<CollectionMutationOutcome.Conflict>(await database.Mutations().CreateAsync(
            owner, Json("""{"game":"pokemon","name":"Pika","quantity":1,"finish":"foil"}"""), Transport, Locale, Cancellation));

        Assert.Equal(before, await database.CopiesAsync(Cancellation));
        Assert.Equal(2, database.EventCount(1713));
        Assert.Equal(2, database.EventCount(1714));
    }

    /// <summary>
    /// A re-verification that needs a print the attempt did not lock retries: here another
    /// writer relinks the group to a different print between the unlocked read and the locks.
    /// </summary>
    [Fact]
    public async Task AReverificationNeedingAnUnlockedPrintRetriesOnce()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterPrintResolved);

        var update = Background(() => database.Mutations().UpdateAsync(owner, ids[0], Json("""{"quantity":3}"""), Transport, Locale, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        await database.Catalog.ExecuteAsync($"UPDATE public.cards SET catalog_print_id = '{P2}' WHERE user_id = '{owner}'", Cancellation);
        gate.Open();

        var updated = Assert.IsType<CollectionMutationOutcome.Succeeded>(await update).Card;
        Assert.Equal((P2, 3), (updated.CatalogPrintId!.Value, updated.CopyCount));
        Assert.Equal("reverify", Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1713).Properties["reason"]);
    }

    [Fact]
    public async Task ForeignKeyBackstopsMapToValidationAndNotFound()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        database.Faults.Throw(CollectionFaultPoint.AfterInsert, 1, ScriptedFaults.ForeignKey("cards_catalog_print_id_fkey"));

        var invalid = Assert.IsType<CollectionMutationOutcome.Invalid>(await database.Mutations().CreateAsync(
            owner, Json($$"""{"catalog_print_id":"{{P1}}","quantity":1,"finish":"nonfoil"}"""), Transport, Locale, Cancellation));
        database.Faults.Clear();
        var missingOwner = await database.Mutations().CreateAsync(
            Guid.NewGuid(), Json("""{"game":"pokemon","name":"Pika","quantity":1,"finish":"foil"}"""), Transport, Locale, Cancellation);

        Assert.Equal(["does not reference a known catalog print"], invalid.Errors["catalog_print_id"]);
        Assert.Equal(1, database.EventCount(1716));
        Assert.IsType<CollectionMutationOutcome.NotFound>(missingOwner);
        Assert.Empty(await database.CopiesAsync(Cancellation));
    }

    // Diagnostics.

    /// <summary>
    /// A committed update logs event <c>1710</c> by kind and counts only: no identifier,
    /// card name, or note.
    /// </summary>
    [Fact]
    public async Task ACommittedUpdateIsLoggedByCountsOnly()
    {
        const string Notes = "binder-note-sentinel";
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 5, Cancellation, printId: P1, notes: Notes);

        var updated = Assert.IsType<CollectionMutationOutcome.Succeeded>(await database.Mutations().UpdateAsync(
            owner, ids[2], Json("""{"quantity":3}"""), Transport, Locale, Cancellation)).Card;

        Assert.Equal(3, updated.CopyCount);
        var entry = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1710);
        Assert.Equal(
            ("update", Transport, 0, 2, 3),
            (entry.Properties["kind"] as string, entry.Properties["transport"] as string, (int)entry.Properties["copiesAdded"]!, (int)entry.Properties["copiesRemoved"]!, (int)entry.Properties["groupSize"]!));
        Assert.InRange((double)entry.Properties["elapsedMs"]!, 0, double.MaxValue);
        foreach (var secret in ids.Append(owner).Append(P1).Select(static id => id.ToString()).Concat(["Lightning Bolt", Notes]))
        {
            Assert.DoesNotContain(secret, entry.SearchableText, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// A validation refusal logs exactly one event <c>1711</c> naming the refused field keys,
    /// never the submitted values.
    /// </summary>
    [Fact]
    public async Task AValidationRefusalIsLoggedByFieldKeysOnly()
    {
        const string Finish = "FOIL";
        var notes = "note-value-sentinel" + string.Concat(Enumerable.Repeat("\U0001F600", 237));
        Assert.Equal(256, notes.EnumerateRunes().Count());
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);

        var refused = Assert.IsType<CollectionMutationOutcome.Invalid>(await database.Mutations().CreateAsync(
            owner,
            Json(JsonSerializer.Serialize(new { game = "pokemon", name = "Pika", quantity = 1, finish = Finish, notes })),
            Transport,
            Locale,
            Cancellation));

        Assert.Equal(["finish", "notes"], refused.Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Empty(await database.CopiesAsync(Cancellation));
        var entry = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1711);
        Assert.Equal(("create", "finish,notes"), (entry.Properties["kind"] as string, entry.Properties["fields"] as string));
        Assert.DoesNotContain(Finish, entry.SearchableText, StringComparison.Ordinal);
        Assert.DoesNotContain("note-value-sentinel", entry.SearchableText, StringComparison.Ordinal);
        Assert.DoesNotContain("\U0001F600", entry.SearchableText, StringComparison.Ordinal);
        Assert.Equal(0, database.EventCount(1710));
    }

    // Observers and the gate.

    [Fact]
    public async Task ObserversRunAfterCommitAndTheirFailureKeepsTheMutation()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var throwing = new RecordingObserver(_ => throw new InvalidOperationException("observer"));
        var recording = new RecordingObserver();
        database.Observers.AddRange([throwing, recording]);

        var created = Assert.IsType<CollectionMutationOutcome.Succeeded>(await database.Mutations().CreateAsync(
            owner, Json("""{"game":"pokemon","name":"Pika","quantity":2,"finish":"foil"}"""), Transport, Locale, Cancellation));
        // The create stands although the first observer threw.
        var stored = await database.CopiesAsync(Cancellation, owner);
        Assert.Equal(2, stored.Count);
        Assert.Contains(created.Card.Id, stored.Select(static copy => copy.Id));
        Assert.IsType<CollectionMutationOutcome.Deleted>(await database.Mutations().DeleteAsync(owner, created.Card.Id, Transport, Cancellation));

        Assert.Equal([(owner, CollectionMutationKind.Create), (owner, CollectionMutationKind.Delete)], recording.Calls);
        Assert.Equal(2, database.EventCount(1712));
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
    }

    [Fact]
    public async Task AClosedGateInsideTheMutationIsUnavailable()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var builder = new DbContextOptionsBuilder<CollectionDbContext>();
        CollectionDbContextOptions.Configure(builder, fixture.TargetWebConnectionString);
        builder.AddInterceptors(ReadOnlyCommandInterceptor.ForGate(new ClosedReadinessGate()));
        var closed = new FixedFactory(builder.Options);

        var outcome = await database.Mutations(closed, new FixedStateProbe(CollectionState.Absent)).CreateAsync(
            owner, Json("""{"game":"pokemon","name":"Pika","quantity":1,"finish":"foil"}"""), Transport, Locale, Cancellation);

        Assert.Equal(CollectionState.Absent, Assert.IsType<CollectionMutationOutcome.Unavailable>(outcome).State);
        Assert.Empty(await database.CopiesAsync(Cancellation));
    }

    private sealed class FixedFactory(DbContextOptions<CollectionDbContext> options) : IDbContextFactory<CollectionDbContext>
    {
        public CollectionDbContext CreateDbContext() => new(options);
    }
}

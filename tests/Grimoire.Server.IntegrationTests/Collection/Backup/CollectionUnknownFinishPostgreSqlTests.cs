using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Collection.CollectionTestDatabase;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// The stored-only finish <c>unknown</c>, which only a backup restore writes, against
/// PostgreSQL: the owner's create and update refuse to introduce it, on the finish, and write
/// nothing.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionUnknownFinishPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Locale = DisplayLocales.EnglishUnitedStates;
    private const string Transport = DiagnosticEvents.CollectionBrowserTransport;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// A create of a new group with finish <c>unknown</c>, of a catalog print or of another game,
    /// and an update of a known finish to <c>unknown</c> fail on the finish and leave the
    /// collection as it was.
    /// </summary>
    [Fact]
    public async Task ACreateOrUpdateThatIntroducesTheUnknownFinishFailsOnTheFinishAndWritesNothing()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var held = await database.InsertCopiesAsync(owner, 1, Cancellation, printId: P1);
        var before = await database.CopiesAsync(Cancellation);
        var service = database.Mutations();

        var print = Assert.IsType<CollectionMutationOutcome.Invalid>(await service.CreateAsync(
            owner, Json($$"""{"catalog_print_id":"{{P1}}","quantity":1,"finish":"unknown"}"""), Transport, Locale, Cancellation));
        var other = Assert.IsType<CollectionMutationOutcome.Invalid>(await service.CreateAsync(
            owner, Json("""{"game":"other","name":"Pika","quantity":1,"finish":"unknown"}"""), Transport, Locale, Cancellation));
        var update = Assert.IsType<CollectionMutationOutcome.Invalid>(await service.UpdateAsync(
            owner, held[0], Json("""{"finish":"unknown"}"""), Transport, Locale, Cancellation));

        Assert.Equal(["must be selected for new collection entries"], print.Errors["finish"]);
        Assert.Equal(["must be selected for new collection entries"], other.Errors["finish"]);
        Assert.Equal(["must be selected for collection entries"], update.Errors["finish"]);
        Assert.Equal(before, await database.CopiesAsync(Cancellation));
        Assert.Equal(0, database.EventCount(1710));
        Assert.Equal(3, database.EventCount(1711));
    }
}

using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// The contracts migrate-collection task 2.3 publishes (design Decisions 3, 7, and 12),
/// without a database: the catalog display formatting and case mapping Collection consumes,
/// the Slice 2 reader, owned-count, and mutation stubs, the post-commit observer
/// notification, and the public field-keyed <c>422</c>.
/// </summary>
public sealed class CollectionContractTests
{
    private static readonly CatalogDisplayFormatting Formatting = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Catalog display formatting.

    public static TheoryData<int, int, string, string> DateTimes() => new()
    {
        { 0, 4, DisplayLocales.EnglishUnitedStates, "Jul 16, 2010 12:04 AM UTC" },
        { 9, 30, DisplayLocales.EnglishUnitedStates, "Jul 16, 2010 9:30 AM UTC" },
        { 12, 0, DisplayLocales.EnglishUnitedStates, "Jul 16, 2010 12:00 PM UTC" },
        { 15, 4, DisplayLocales.EnglishUnitedStates, "Jul 16, 2010 3:04 PM UTC" },
        { 23, 59, DisplayLocales.EnglishUnitedStates, "Jul 16, 2010 11:59 PM UTC" },
        { 0, 4, DisplayLocales.EnglishGreatBritain, "16 Jul 2010 00:04 UTC" },
        { 9, 5, DisplayLocales.EnglishGreatBritain, "16 Jul 2010 09:05 UTC" },
        { 15, 4, DisplayLocales.EnglishGreatBritain, "16 Jul 2010 15:04 UTC" }
    };

    /// <summary>Phoenix <c>Localization.format_datetime/2</c> of a UTC instant.</summary>
    [Theory]
    [MemberData(nameof(DateTimes))]
    public void DateTimeDisplayMatchesPhoenix(int hour, int minute, string locale, string expected)
    {
        var instant = new DateTimeOffset(2010, 7, 16, hour, minute, 42, TimeSpan.Zero);

        Assert.Equal(expected, DateTimeDisplayProductRule.Format(instant, locale));
        Assert.Equal(expected, Formatting.FormatDateTime(instant, locale));
    }

    /// <summary>A non-UTC offset is shown as the same instant in UTC, across a date boundary.</summary>
    [Fact]
    public void DateTimeDisplayConvertsToUtc()
    {
        var instant = new DateTimeOffset(2010, 7, 16, 22, 15, 0, TimeSpan.FromHours(-5));

        Assert.Equal("Jul 17, 2010 3:15 AM UTC", Formatting.FormatDateTime(instant, DisplayLocales.EnglishUnitedStates));
        Assert.Equal("17 Jul 2010 03:15 UTC", Formatting.FormatDateTime(instant, DisplayLocales.EnglishGreatBritain));
        Assert.Null(Formatting.FormatDateTime(null, DisplayLocales.EnglishUnitedStates));
    }

    /// <summary>Phoenix <c>Localization.format_currency/3</c>, through the published contract.</summary>
    [Theory]
    [InlineData("1234.5", DisplayCurrencies.Usd, DisplayLocales.EnglishUnitedStates, "$1,234.50")]
    [InlineData("1234.5", DisplayCurrencies.Usd, DisplayLocales.EnglishGreatBritain, "US$1,234.50")]
    [InlineData("0.125", DisplayCurrencies.Eur, DisplayLocales.EnglishUnitedStates, "€0.13")]
    [InlineData("1000000", DisplayCurrencies.Eur, DisplayLocales.EnglishGreatBritain, "€1,000,000.00")]
    public void CurrencyDisplayMatchesTheCatalogRule(string value, string currency, string locale, string expected)
    {
        var amount = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(expected, Formatting.FormatCurrency(amount, currency, locale));
        Assert.Equal(PriceDisplayProductRule.Format(amount, currency, locale), Formatting.FormatCurrency(amount, currency, locale));
        Assert.Null(Formatting.FormatCurrency(null, currency, locale));
    }

    [Fact]
    public void CurrencyDisplayRefusesAnUnsupportedCurrency()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Formatting.FormatCurrency(1m, "GBP", DisplayLocales.EnglishUnitedStates));
    }

    /// <summary>
    /// The promoted case mapping is the catalog's own: <c>ElixirText</c> delegates to it, so
    /// both answer identically, including where .NET's invariant mapping differs.
    /// </summary>
    [Theory]
    [InlineData("Straße")]
    [InlineData("ǅungla")]
    [InlineData("İstanbul")]
    [InlineData("ΣΊΣΥΦΟΣ")]
    [InlineData("æther vial")]
    [InlineData("")]
    public void TheCaseMappingContractIsTheCatalogsMapping(string value)
    {
        Assert.Equal(ElixirText.Downcase(value), ElixirCaseMapping.Downcase(value));
        Assert.Equal(ElixirText.Upcase(value), ElixirCaseMapping.Upcase(value));
        Assert.Equal(ElixirText.Capitalize(value), ElixirCaseMapping.Capitalize(value));
        Assert.Equal("STRASSE", ElixirCaseMapping.Upcase("Straße"));
    }

    [Fact]
    public void TheBinaryOrderIsOrdinalOverUtf8()
    {
        string[] values = ["b", "B", "a", "é", "z", "Z"];

        Assert.Equal(["B", "Z", "a", "b", "z", "é"], values.Order(ElixirCaseMapping.BinaryComparer));
        Assert.Equal(values.Order(ElixirText.BinaryComparer), values.Order(ElixirCaseMapping.BinaryComparer));
        Assert.True(ElixirCaseMapping.CompareBinary("a", "b") < 0);
        Assert.True(ElixirCaseMapping.CompareBinary(null, "a") < 0);
        Assert.Equal(0, ElixirCaseMapping.CompareBinary("é", "é"));
    }

    [Fact]
    public void TheCatalogShapeVersionContractNamesTheCatalogManifest()
    {
        Assert.Equal("catalog", CatalogShapeVersion.ShapeName);
        Assert.Equal(CatalogShapeVersion.ManifestVersion, Features.Catalog.Internal.Persistence.CatalogShape.ManifestVersion);
    }

    // Slice 2 stubs.

    [Fact]
    public async Task TheOwnedCopyCountsStubAnswersAnEmptyRequestWithoutAProbe()
    {
        var probe = new FakeProbe(new CollectionStateResult(CollectionState.Absent, "collection_shape_absent"));
        var counts = new StubCollectionOwnedCopyCounts(probe);

        var result = await counts.GetOwnedCopyCountsAsync(Guid.NewGuid(), [], Cancellation);

        Assert.Empty(Assert.IsType<CollectionOwnedCopyCountsResult.Available>(result).Counts);
        Assert.Equal(0, probe.Calls);
    }

    [Theory]
    [InlineData(CollectionState.Absent)]
    [InlineData(CollectionState.Incompatible)]
    public async Task TheStubsAnswerUnavailableWhenTheGateFails(CollectionState state)
    {
        var probe = new FakeProbe(new CollectionStateResult(state, "reason"));

        var counts = await new StubCollectionOwnedCopyCounts(probe).GetOwnedCopyCountsAsync(Guid.NewGuid(), [Guid.NewGuid()], Cancellation);
        var read = await new StubCollectionReader(probe).ReadAsync(Guid.NewGuid(), Cancellation);

        Assert.Equal(state, Assert.IsType<CollectionOwnedCopyCountsResult.Unavailable>(counts).State);
        Assert.Equal(state, Assert.IsType<CollectionReadResult.Unavailable>(read).State);
    }

    [Fact]
    public async Task TheStubsAnswerZerosAndAnEmptyCollectionWhenAvailable()
    {
        var probe = new FakeProbe(new CollectionStateResult(CollectionState.Available, "collection_available"));
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        var counts = await new StubCollectionOwnedCopyCounts(probe).GetOwnedCopyCountsAsync(Guid.NewGuid(), [first, second, first], Cancellation);
        var read = await new StubCollectionReader(probe).ReadAsync(Guid.NewGuid(), Cancellation);

        Assert.Equal(
            new Dictionary<Guid, int> { [first] = 0, [second] = 0 },
            Assert.IsType<CollectionOwnedCopyCountsResult.Available>(counts).Counts);
        var available = Assert.IsType<CollectionReadResult.Available>(read);
        Assert.Empty(available.Groups);
        Assert.Equal(CollectionAggregates.Empty, available.Aggregates);
    }

    [Fact]
    public async Task TheReadServiceStubListsNothingAndFindsNothing()
    {
        var service = new StubCollectionReadService();

        var list = await service.ListAsync(Guid.NewGuid(), CollectionSort.NameIdentity, DisplayLocales.EnglishUnitedStates, Cancellation);

        Assert.Empty(list.Cards);
        Assert.Null(await service.GetAsync(Guid.NewGuid(), Guid.NewGuid(), DisplayLocales.EnglishUnitedStates, Cancellation));
    }

    // Post-commit notification.

    /// <summary>
    /// An observer that throws never fails the mutation: the notifier logs event
    /// <c>1712</c> with the kind and exception type only, and still notifies the rest.
    /// </summary>
    [Fact]
    public async Task AnObserverFailureIsLoggedAndSwallowed()
    {
        using var logs = new TestLogCollectorProvider();
        using var loggers = LoggerFactory.Create(builder => builder.AddProvider(logs));
        var after = new RecordingObserver();
        var notifier = new CollectionMutationNotifier(
            [new ThrowingObserver(), after],
            loggers.CreateLogger<CollectionMutationNotifier>());
        var owner = Guid.NewGuid();

        await notifier.NotifyAsync(owner, CollectionMutationKind.Delete, Cancellation);

        Assert.Equal([(owner, CollectionMutationKind.Delete)], after.Calls);
        var entry = Assert.Single(logs.Entries);
        Assert.Equal(1712, entry.EventId.Id);
        Assert.Equal("delete", entry.Properties["kind"] as string);
        Assert.Equal(nameof(InvalidOperationException), entry.Properties["errorType"] as string);
        Assert.DoesNotContain(ThrowingObserver.Secret, entry.SearchableText, StringComparison.Ordinal);
        Assert.DoesNotContain(owner.ToString(), entry.SearchableText, StringComparison.OrdinalIgnoreCase);
    }

    // Public failures.

    [Fact]
    public async Task TheFieldKeyedUnprocessableEntityIsPhoenixsChangesetEnvelope()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await PublicApiFailures.WriteUnprocessableEntityAsync(
            context,
            new Dictionary<string, IReadOnlyList<string>>
            {
                ["quantity"] = ["must be greater than 0"],
                ["finish"] = ["can't be blank"]
            });

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, context.Response.StatusCode);
        Assert.StartsWith("application/json", context.Response.ContentType, StringComparison.Ordinal);
        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body, cancellationToken: Cancellation);
        var errors = Assert.Single(document.RootElement.EnumerateObject());
        Assert.Equal("errors", errors.Name);
        Assert.Equal(
            ["quantity:must be greater than 0", "finish:can't be blank"],
            errors.Value.EnumerateObject().Select(static field => $"{field.Name}:{Assert.Single(field.Value.EnumerateArray()).GetString()}"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            PublicApiFailures.WriteUnprocessableEntityAsync(new DefaultHttpContext(), new Dictionary<string, IReadOnlyList<string>>()));
    }

    private sealed class FakeProbe(CollectionStateResult result) : ICollectionStateProbe
    {
        public int Calls { get; private set; }

        public Task<CollectionStateResult> ObserveAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(result);
        }
    }

    private sealed class ThrowingObserver : ICollectionMutationObserver
    {
        public const string Secret = "Lightning Bolt owner secret";

        public Task OnCommittedAsync(Guid ownerId, CollectionMutationKind kind, CancellationToken cancellationToken) =>
            throw new InvalidOperationException(Secret);
    }

    private sealed class RecordingObserver : ICollectionMutationObserver
    {
        public List<(Guid, CollectionMutationKind)> Calls { get; } = [];

        public Task OnCommittedAsync(Guid ownerId, CollectionMutationKind kind, CancellationToken cancellationToken)
        {
            Calls.Add((ownerId, kind));
            return Task.CompletedTask;
        }
    }
}

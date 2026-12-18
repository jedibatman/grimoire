using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using ArchUnitNET.Domain;
using ArchUnitNET.Fluent.Syntax.Elements.Types;
using ArchUnitNET.Loader;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using MisplacedFeatureImplementation = Grimoire.Server.Features.ArchitectureProbe.MisplacedFeatureImplementation;
using MisplacedProbeProductRule = Grimoire.Server.Features.ArchitectureProbe.Contracts.MisplacedProbeProductRule;
using ReflectionAssembly = System.Reflection.Assembly;
using ReflectionType = System.Type;
using UnmarkedProbeProductRule = Grimoire.Server.Features.ArchitectureProbe.Contracts.UnmarkedProbeProductRule;
using ValidProbeProductRule = Grimoire.Server.Features.ArchitectureProbe.Internal.Rules.ValidProbeProductRule;

namespace Grimoire.Server.Tests;

public sealed class ArchitectureBoundaryTests
{
    private const string FeatureNamespace = "Grimoire.Server.Features";
    private const string SharedContractsNamespace = $"{FeatureNamespace}.Contracts";
    private const string InfrastructureNamespace = "Grimoire.Server.Infrastructure";
    private const string ProductRuleSuffix = "ProductRule";
    private static readonly ReflectionAssembly ServerAssembly = typeof(Program).Assembly;
    private static readonly Architecture ServerArchitecture = new ArchLoader()
        .LoadAssemblies(ServerAssembly)
        .Build();
    private static readonly string[] FeatureNames = DiscoverFeatureNames(ServerAssembly);
    private static readonly ReflectionAssembly ProbeAssembly = typeof(ArchitectureBoundaryTests).Assembly;
    private static readonly Architecture ProbeArchitecture = new ArchLoader()
        .LoadAssemblies(ProbeAssembly)
        .Build();
    private const string ProbeNamespace = "Grimoire.Server.Features.ProbeA";
    private const string ProbeAInternal = $"{ProbeNamespace}.Internal";
    private const string ProbeInfrastructure = "Grimoire.Server.Infrastructure.ArchitectureProbe";
    private const string CatalogNamespace = $"{FeatureNamespace}.Catalog";
    private const string CatalogInternal = $"{CatalogNamespace}.Internal";
    private const string OperationsNamespace = $"{FeatureNamespace}.Operations";
    private const string CollectionNamespace = $"{FeatureNamespace}.Collection";
    private const string CollectionInternal = $"{CollectionNamespace}.Internal";
    private const string DecksNamespace = $"{FeatureNamespace}.Decks";
    private const string DecksInternal = $"{DecksNamespace}.Internal";

    /// <summary>The Decks internal areas.</summary>
    private static readonly string[] DecksInternalAreas =
        ["Banlists", "Construction", "Http", "Import.Parsing", "Import.Preview", "Persistence", "Reporting", "Validation"];
    private const string AnalyticsNamespace = $"{FeatureNamespace}.Analytics";
    private const string AnalyticsInternal = $"{AnalyticsNamespace}.Internal";

    /// <summary>The Analytics internal areas.</summary>
    private static readonly string[] AnalyticsInternalAreas =
        ["Capture", "Dashboard", "Entitlement", "Events", "Http", "Jobs", "Persistence", "Rules", "Usage"];

    private const string PlaytestingNamespace = $"{FeatureNamespace}.Playtesting";
    private const string PlaytestingInternal = $"{PlaytestingNamespace}.Internal";

    /// <summary>The Playtesting internal areas.</summary>
    private static readonly string[] PlaytestingInternalAreas =
        ["Adapter", "Banlists", "Commands", "Coverage", "Game", "Glossary", "Http", "Persistence", "Readiness", "Sessions", "Start"];

    /// <summary>The two banlist tables: the one pair two feature contexts may both map.</summary>
    private static readonly string[] BanlistTables = ["mtg_banlist_entries", "mtg_banlist_snapshots"];

    /// <summary>The contexts that may map the banlist tables: Decks owns them and reads; Playtesting only inserts.</summary>
    private static readonly string[] BanlistContexts =
        [$"{FeatureNamespace}.Decks.Internal.Persistence.DecksDbContext", $"{PlaytestingInternal}.Persistence.PlaytestingDbContext"];

    /// <summary>The members the banlist writer may call on a banlist entity type's context and sets.</summary>
    private static readonly string[] BanlistInsertMethods = ["Add", "AddAsync", "AddRange", "AddRangeAsync", "Set"];
    private static readonly string[] ChangeTrackingMethods =
        ["Update", "UpdateRange", "Remove", "RemoveRange", "Attach", "AttachRange", "Entry"];

    /// <summary>The Collection internal areas.</summary>
    private static readonly string[] CollectionInternalAreas = ["Backup", "Http", "Import", "Mutation", "Persistence", "Portability", "Reading", "Rules"];

    /// <summary>
    /// The named Catalog internal areas, including the catalog operations areas and the
    /// <c>Composition</c> area that holds the support registration interface. Any area whose name
    /// ends in <see cref="CatalogSupportAreaSuffix"/> is accepted as well.
    /// </summary>
    private static readonly string[] CatalogInternalAreas =
        [
            "Admin", "Composition", "DeckSupport", "Http", "Ingestion", "Jobs", "Persistence", "Pricing", "PlaytestSupport", "Reading", "Rules",
            "RulesSupport", "Scryfall", "Seed", "Signals", "Summaries", "Symbology"
        ];

    /// <summary>The suffix of a Catalog consumer-support area, <c>&lt;Consumer&gt;Support</c>.</summary>
    private const string CatalogSupportAreaSuffix = "Support";

    /// <summary>Ambient clock reads that bypass the injected <see cref="TimeProvider"/>.</summary>
    private static readonly (ReflectionType Type, string Getter)[] AmbientClockGetters =
    [
        (typeof(DateTime), "get_UtcNow"),
        (typeof(DateTime), "get_Now"),
        (typeof(DateTime), "get_Today"),
        (typeof(DateTimeOffset), "get_UtcNow"),
        (typeof(DateTimeOffset), "get_Now")
    ];

    /// <summary>
    /// A table named where a statement reads, writes, or locks it: after <c>FROM</c>,
    /// <c>JOIN</c>, <c>UPDATE</c>, <c>INTO</c>, <c>TABLE</c>, <c>TRUNCATE</c>, <c>USING</c>, or
    /// <c>COPY</c>, optionally <c>ONLY</c>, schema-qualified or not, quoted or not. A column
    /// such as <c>catalog_print_id</c>, a foreign key's <c>REFERENCES</c> target, and a
    /// <c>pg_catalog</c> lookup by name are not queries of the table. It does not see a second
    /// table in a comma-separated <c>FROM</c> list or a table name built by interpolation; Decks
    /// SQL uses neither today.
    /// </summary>
    private static readonly Regex QueriedTable = new(
        """\b(?:FROM|JOIN|UPDATE|INTO|TABLE|TRUNCATE|USING|COPY)\s+(?:ONLY\s+)?(?:"?[A-Za-z_][A-Za-z0-9_]*"?\s*\.\s*)?"?(?<table>[A-Za-z_][A-Za-z0-9_]*)"?""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The table-name prefixes of the Catalog and Collection features.</summary>
    private static readonly string[] ForeignTablePrefixes = ["catalog_", "collection_"];

    private static readonly OpCode[] OneByteOpCodes = OpCodeTable(twoByte: false);
    private static readonly OpCode[] TwoByteOpCodes = OpCodeTable(twoByte: true);

    [Fact]
    public void FeatureTypesAreEitherExplicitContractsOrInternalImplementation()
    {
        Assert.NotEmpty(FeatureNames);

        var violations = FindFeaturePlacementViolations(ServerAssembly.GetTypes());

        Assert.Empty(violations);
    }

    [Fact]
    public void FeatureContractsAreExternallyVisible()
    {
        var violations = ServerAssembly
            .GetTypes()
            .Where(static type => IsFeatureContract(type.Namespace) && !type.IsVisible)
            .Select(static type => type.FullName)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void ExternalAndCrossFeatureCodeDependsOnlyOnExplicitContracts()
    {
        foreach (var featureName in FeatureNames)
        {
            // A namespace pattern that matched nothing would make the rule pass vacuously.
            Assert.NotEmpty(FeatureInternals(featureName).GetObjects(ServerArchitecture));
            Assert.NotEmpty(ExternalTo(featureName).GetObjects(ServerArchitecture));
        }

        Assert.Empty(FindFeatureBoundaryViolations(ServerArchitecture, FeatureNames, AllTypes));
    }

    /// <summary>
    /// The method-body half of the rule above. The type-level rule does not see a reference
    /// that exists only inside the compiler-generated state machine, lambda, or closure of a
    /// method, such as the top-level <c>Program</c>'s async statements. This rule reads, for
    /// every type outside a feature (nested compiler-generated types included, reported as
    /// their outermost type), its base type, interfaces, fields, method signatures, locals,
    /// and every type, field, and method operand in its IL.
    /// </summary>
    [Fact]
    public void CodeOutsideAFeatureNeverReachesItsInternalsInMethodBodies()
    {
        Assert.Contains(ServerAssembly.GetTypes(), static type => type is { Name: "Program", Namespace: null });

        Assert.Empty(FindFeatureInternalReferences(ServerAssembly.GetTypes(), FeatureNames));
    }

    [Fact]
    public void MethodBodyRuleReportsExactlyTheProbeViolations()
    {
        var violations = FindFeatureInternalReferences(
            ProbeAssembly.GetTypes().Where(static type =>
                type.FullName?.StartsWith("Grimoire.Server.Tests.", StringComparison.Ordinal) != true),
            DiscoverFeatureNames(ProbeAssembly));

        Assert.Equal(
            new[]
            {
                "ProbeA internal referenced by: GlobalProbeConsumer",
                $"ProbeA internal referenced by: {ProbeInfrastructure}.InfrastructureProbeConsumer",
                "ProbeA internal referenced by: Grimoire.Server.Features.ProbeB.Internal.ProbeBConsumer"
            }.Order(StringComparer.Ordinal),
            violations);
    }

    [Fact]
    public void InfrastructureDoesNotDependOnFeatureInternals()
    {
        Assert.NotEmpty(InfrastructureTypes().GetObjects(ServerArchitecture));
        Assert.NotEmpty(AllFeatureInternals().GetObjects(ServerArchitecture));

        Assert.Empty(FindInfrastructureViolations(ServerArchitecture, AllTypes));
    }

    [Fact]
    public void DependencyRulesReportExactlyTheProbeViolations()
    {
        var featureViolations = FindFeatureBoundaryViolations(
            ProbeArchitecture,
            DiscoverFeatureNames(ProbeAssembly),
            IsProbeSubject);
        var infrastructureViolations = FindInfrastructureViolations(
            ProbeArchitecture,
            IsProbeSubject);

        Assert.Equal(
            new[]
            {
                $"ProbeA contract exposes internal: {ProbeNamespace}.Contracts.LeakyProbeAContract",
                $"ProbeA internal referenced by: {ProbeInfrastructure}.InfrastructureProbeConsumer",
                "ProbeA internal referenced by: Grimoire.Server.Features.ProbeB.Internal.ProbeBConsumer"
            }.Order(StringComparer.Ordinal),
            featureViolations);
        Assert.Equal(
            [$"{ProbeInfrastructure}.InfrastructureProbeConsumer"],
            infrastructureViolations);
    }

    [Fact]
    public void FeatureOwnedDbContextsLiveInFeatureInternals()
    {
        var contexts = ServerAssembly
            .GetTypes()
            .Where(static type => typeof(DbContext).IsAssignableFrom(type))
            .ToArray();

        Assert.Contains(typeof(PlatformDbContext), contexts);
        Assert.Contains(
            contexts,
            static type => IsNamespaceWithin(type.Namespace, $"{FeatureNamespace}.Catalog.Internal"));
        Assert.Empty(FindDbContextPlacementViolations(contexts));
    }

    [Fact]
    public void FeatureContractImplementationsLiveInTheirFeatureInternals()
    {
        var contractInterfaces = ServerAssembly
            .GetTypes()
            .Where(static type => type.IsInterface && IsFeatureContract(type.Namespace))
            .ToArray();

        Assert.NotEmpty(contractInterfaces);
        Assert.Empty(FindContractImplementationViolations(ServerAssembly.GetTypes()));
    }

    [Fact]
    public void PersistencePlacementProbesAreRejected()
    {
        var probeTypes = ProbeAssembly
            .GetTypes()
            .Where(static type => IsProbeSubject(type.FullName ?? type.Name))
            .ToArray();

        Assert.Equal(
            [$"{ProbeInfrastructure}.MisplacedProbeDbContext"],
            FindDbContextPlacementViolations(
                probeTypes.Where(static type => typeof(DbContext).IsAssignableFrom(type))));
        Assert.Equal(
            [$"{ProbeInfrastructure}.MisplacedProbeAService"],
            FindContractImplementationViolations(probeTypes));
    }

    /// <summary>
    /// Feature internals read and write only through the platform connection: none reaches
    /// the hardened read-only connection the identity preflight uses.
    /// </summary>
    [Theory]
    [InlineData("Accounts")]
    [InlineData("Catalog")]
    [InlineData("Operations")]
    [InlineData("Collection")]
    [InlineData("Analytics")]
    [InlineData("Decks")]
    [InlineData("Playtesting")]
    public void FeatureInternalsNeverUseTheReadOnlyConnection(string feature)
    {
        const string readOnlyConnectionType = "Grimoire.Server.Infrastructure.Persistence.ReadOnlyConnection";
        Assert.NotNull(ServerAssembly.GetType(readOnlyConnectionType));
        Assert.NotEmpty(FeatureInternals(feature).GetObjects(ServerArchitecture));

        var readOnlyConnection = Types().That().HaveFullName(readOnlyConnectionType);
        Assert.Single(readOnlyConnection.GetObjects(ServerArchitecture));

        var rule = Types()
            .That()
            .Are(FeatureInternals(feature))
            .Should()
            .NotDependOnAny(readOnlyConnection)
            .Because("feature persistence binds only to the platform connection");

        Assert.Empty(FailedSubjects(rule, ServerArchitecture, AllTypes));
    }

    [Fact]
    public void ProductRulesFollowMarkerNamingAndPlacementConvention()
    {
        var violations = FindProductRuleConventionViolations(ServerAssembly.GetTypes());

        Assert.Empty(violations);
    }

    [Fact]
    public void EachFeatureComposesThroughOneInternalModule()
    {
        var modules = ServerAssembly
            .GetTypes()
            .Where(static type =>
                type is { IsClass: true, IsAbstract: false } &&
                typeof(IFeatureModule).IsAssignableFrom(type))
            .ToArray();

        Assert.All(modules, static module =>
        {
            var featureName = GetFeatureName(module.Namespace);
            Assert.NotNull(featureName);
            Assert.True(
                IsNamespaceWithin(module.Namespace, $"{FeatureNamespace}.{featureName}.Internal"),
                $"{module.FullName} must live beneath its feature's Internal namespace.");
            Assert.False(module.IsVisible, $"{module.FullName} must not be public.");
        });
        Assert.Equal(
            FeatureNames,
            modules
                .Select(static module => GetFeatureName(module.Namespace)!)
                .Order(StringComparer.Ordinal)
                .ToArray());
    }

    /// <summary>
    /// The test-only policy probe endpoints live in the integration
    /// test host and never in the application assembly: no probe type, no reference to a
    /// test assembly, and no <c>/__probe</c> or <c>/__policy</c> route literal.
    /// </summary>
    [Fact]
    public void PolicyProbeEndpointsStayOutOfTheApplicationAssembly()
    {
        Assert.DoesNotContain(
            ServerAssembly.GetTypes(),
            static type => type.Name.Contains("PolicyProbe", StringComparison.Ordinal));
        Assert.DoesNotContain(
            ServerAssembly.GetReferencedAssemblies(),
            static name => name.Name is { } assembly &&
                           (assembly.EndsWith("Tests", StringComparison.Ordinal) ||
                            assembly.StartsWith("xunit", StringComparison.OrdinalIgnoreCase) ||
                            assembly is "Microsoft.AspNetCore.TestHost" or "Microsoft.AspNetCore.Mvc.Testing"));

        var literals = UserStrings(ServerAssembly);
        Assert.NotEmpty(literals);
        Assert.DoesNotContain(literals, static literal =>
            literal.Contains("/__probe", StringComparison.OrdinalIgnoreCase) ||
            literal.Contains("/__policy", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ArchitectureConventionProbesAreRejected()
    {
        var misplacedFeatureViolations = FindFeaturePlacementViolations(
            [typeof(MisplacedFeatureImplementation)]);
        var productRuleViolations = FindProductRuleConventionViolations(
            [
                typeof(UnmarkedProbeProductRule),
                typeof(MisplacedProbeProductRule),
                typeof(ValidProbeProductRule)
            ]);

        Assert.Single(misplacedFeatureViolations);
        Assert.Contains(
            productRuleViolations,
            static violation => violation.Contains("must implement", StringComparison.Ordinal));
        Assert.Contains(
            productRuleViolations,
            static violation => violation.Contains("Internal.Rules", StringComparison.Ordinal));
        Assert.DoesNotContain(
            productRuleViolations,
            static violation => violation.Contains(
                nameof(ValidProbeProductRule),
                StringComparison.Ordinal));
    }

    [Fact]
    public void CatalogInternalsFollowTheDesignLayout()
    {
        var catalogInternals = ServerAssembly
            .GetTypes()
            .Where(static type => !type.IsNested && IsNamespaceWithin(type.Namespace, CatalogInternal))
            .ToArray();

        Assert.NotEmpty(catalogInternals);
        Assert.Empty(catalogInternals
            .Where(static type => !IsCatalogLayoutPlacement(
                type.Namespace,
                typeof(IFeatureModule).IsAssignableFrom(type)))
            .Select(static type => type.FullName));
    }

    [Fact]
    public void CatalogLayoutRejectsUnlistedAreasAndLooseInternals()
    {
        Assert.True(IsCatalogLayoutPlacement(CatalogInternal, isFeatureModule: true));
        Assert.True(IsCatalogLayoutPlacement($"{CatalogInternal}.Rules", isFeatureModule: false));
        Assert.True(IsCatalogLayoutPlacement($"{CatalogInternal}.Persistence.Search", isFeatureModule: false));
        Assert.False(IsCatalogLayoutPlacement(CatalogInternal, isFeatureModule: false));
        Assert.False(IsCatalogLayoutPlacement($"{CatalogInternal}.Search", isFeatureModule: false));
        Assert.False(IsCatalogLayoutPlacement($"{CatalogInternal}.RulesExtra", isFeatureModule: false));

        // A consumer-support area needs no entry in the named list; only the suffix rule admits it.
        Assert.True(IsCatalogLayoutPlacement($"{CatalogInternal}.Composition", isFeatureModule: false));
        Assert.True(IsCatalogLayoutPlacement($"{CatalogInternal}.ImportsSupport", isFeatureModule: false));
        Assert.True(IsCatalogLayoutPlacement($"{CatalogInternal}.ImportsSupport.Reading", isFeatureModule: false));
        Assert.False(IsCatalogLayoutPlacement($"{CatalogInternal}.Support", isFeatureModule: false));
        Assert.False(IsCatalogLayoutPlacement($"{CatalogInternal}.SupportImports", isFeatureModule: false));
        Assert.False(IsCatalogLayoutPlacement($"{CatalogInternal}.ImportsSupporting", isFeatureModule: false));
        Assert.False(IsCatalogLayoutPlacement($"{CatalogInternal}Support", isFeatureModule: false));
    }

    [Fact]
    public void CatalogSupportRegistrationsLiveInSupportAreas()
    {
        var registrationInterface = ServerAssembly.GetType(
            $"{CatalogInternal}.Composition.ICatalogSupportRegistration",
            throwOnError: true)!;
        var registrations = ServerAssembly
            .GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && registrationInterface.IsAssignableFrom(type))
            .ToArray();

        // None exist yet: existing registrations stay in CatalogModule until a change edits them.
        Assert.All(registrations, static registration => Assert.True(
            IsCatalogSupportArea(registration.Namespace),
            $"{registration.FullName} must live in a Catalog internal area named <Consumer>{CatalogSupportAreaSuffix}."));

        Assert.True(IsCatalogSupportArea($"{CatalogInternal}.ImportsSupport"));
        Assert.True(IsCatalogSupportArea($"{CatalogInternal}.ImportsSupport.Registration"));
        Assert.False(IsCatalogSupportArea($"{CatalogInternal}.Composition"));
        Assert.False(IsCatalogSupportArea($"{CatalogInternal}.Support"));
        Assert.False(IsCatalogSupportArea(CatalogInternal));
        Assert.False(IsCatalogSupportArea("Grimoire.Server.Features.Decks.Internal.ImportsSupport"));
    }

    [Fact]
    public void CatalogProductRulesLiveInCatalogRules()
    {
        var catalogTypes = ServerAssembly
            .GetTypes()
            .Where(static type => IsNamespaceWithin(type.Namespace, CatalogNamespace))
            .ToArray();
        var catalogRules = catalogTypes
            .Where(static type =>
                type is { IsClass: true, IsAbstract: false } &&
                typeof(IProductRule).IsAssignableFrom(type))
            .ToArray();

        Assert.NotEmpty(catalogRules);
        Assert.All(catalogRules, static rule => Assert.True(
            IsNamespaceWithin(rule.Namespace, $"{CatalogInternal}.Rules"),
            $"{rule.FullName} must live beneath {CatalogInternal}.Rules."));
        Assert.Empty(FindProductRuleConventionViolations(catalogTypes));
    }

    [Fact]
    public void CatalogNeverDependsOnAccountsInternals()
    {
        var catalog = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(CatalogNamespace));
        Assert.NotEmpty(catalog.GetObjects(ServerArchitecture));
        Assert.NotEmpty(FeatureInternals("Accounts").GetObjects(ServerArchitecture));

        var rule = Types()
            .That()
            .Are(catalog)
            .Should()
            .NotDependOnAny(FeatureInternals("Accounts"))
            .Because("Catalog reads the caller only through the Accounts contracts");

        Assert.Empty(FailedSubjects(rule, ServerArchitecture, AllTypes));
    }

    [Fact]
    public void CollectionInternalsFollowTheDesignLayout()
    {
        var collectionInternals = ServerAssembly
            .GetTypes()
            .Where(static type => !type.IsNested && IsNamespaceWithin(type.Namespace, CollectionInternal))
            .ToArray();

        Assert.NotEmpty(collectionInternals);
        Assert.Empty(collectionInternals
            .Where(static type => !IsCollectionLayoutPlacement(
                type.Namespace,
                typeof(IFeatureModule).IsAssignableFrom(type)))
            .Select(static type => type.FullName));
        Assert.False(IsCollectionLayoutPlacement(CollectionInternal, isFeatureModule: false));
        Assert.False(IsCollectionLayoutPlacement($"{CollectionInternal}.Search", isFeatureModule: false));
        Assert.Empty(FindProductRuleConventionViolations(ServerAssembly
            .GetTypes()
            .Where(static type => IsNamespaceWithin(type.Namespace, CollectionNamespace))));
    }

    /// <summary>
    /// Collection reads the caller and the catalog only through their published contracts.
    /// </summary>
    [Theory]
    [InlineData("Accounts")]
    [InlineData("Catalog")]
    [InlineData("Operations")]
    public void CollectionNeverDependsOnAnotherFeaturesInternals(string feature)
    {
        var collection = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(CollectionNamespace));
        Assert.NotEmpty(collection.GetObjects(ServerArchitecture));
        Assert.NotEmpty(FeatureInternals(feature).GetObjects(ServerArchitecture));

        var rule = Types()
            .That()
            .Are(collection)
            .Should()
            .NotDependOnAny(FeatureInternals(feature))
            .Because($"Collection reaches {feature} only through its contracts");

        Assert.Empty(FailedSubjects(rule, ServerArchitecture, AllTypes));
    }

    [Fact]
    public void DecksInternalsFollowTheDesignLayout()
    {
        var decksInternals = ServerAssembly
            .GetTypes()
            .Where(static type => !type.IsNested && IsNamespaceWithin(type.Namespace, DecksInternal))
            .ToArray();

        Assert.NotEmpty(decksInternals);
        Assert.Empty(decksInternals
            .Where(static type => !IsDecksLayoutPlacement(
                type.Namespace,
                typeof(IFeatureModule).IsAssignableFrom(type)))
            .Select(static type => type.FullName));
        Assert.False(IsDecksLayoutPlacement(DecksInternal, isFeatureModule: false));
        Assert.False(IsDecksLayoutPlacement($"{DecksInternal}.Import", isFeatureModule: false));
        Assert.False(IsDecksLayoutPlacement($"{DecksInternal}.Simulation", isFeatureModule: false));
        Assert.True(IsDecksLayoutPlacement($"{DecksInternal}.Import.Parsing", isFeatureModule: false));
        Assert.Empty(FindProductRuleConventionViolations(ServerAssembly
            .GetTypes()
            .Where(static type => IsNamespaceWithin(type.Namespace, DecksNamespace))));
    }

    /// <summary>
    /// Decks reaches the caller, the catalog, the collection, and jobs only through their
    /// published contracts.
    /// </summary>
    [Theory]
    [InlineData("Accounts")]
    [InlineData("Analytics")]
    [InlineData("Catalog")]
    [InlineData("Collection")]
    [InlineData("Operations")]
    public void DecksNeverDependsOnAnotherFeaturesInternals(string feature)
    {
        var decks = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(DecksNamespace));
        Assert.NotEmpty(decks.GetObjects(ServerArchitecture));
        Assert.NotEmpty(FeatureInternals(feature).GetObjects(ServerArchitecture));

        var rule = Types()
            .That()
            .Are(decks)
            .Should()
            .NotDependOnAny(FeatureInternals(feature))
            .Because($"Decks reaches {feature} only through its contracts");

        Assert.Empty(FailedSubjects(rule, ServerArchitecture, AllTypes));
    }

    /// <summary>
    /// Catalog and Collection never depend on Decks: Decks consumes their contracts, and the
    /// dependency runs one way.
    /// </summary>
    [Theory]
    [InlineData("Catalog")]
    [InlineData("Collection")]
    public void ProviderFeaturesNeverDependOnDecks(string feature)
    {
        var provider = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern($"{FeatureNamespace}.{feature}"));
        var decks = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(DecksNamespace));
        Assert.NotEmpty(provider.GetObjects(ServerArchitecture));
        Assert.NotEmpty(decks.GetObjects(ServerArchitecture));

        var rule = Types()
            .That()
            .Are(provider)
            .Should()
            .NotDependOnAny(decks)
            .Because($"Decks consumes {feature} contracts; {feature} knows nothing of Decks");

        Assert.Empty(FailedSubjects(rule, ServerArchitecture, AllTypes));
    }

    [Fact]
    public void AnalyticsInternalsFollowTheDesignLayout()
    {
        var analyticsTypes = ServerAssembly
            .GetTypes()
            .Where(static type => !type.IsNested && IsNamespaceWithin(type.Namespace, AnalyticsNamespace))
            .ToArray();

        Assert.NotEmpty(analyticsTypes);
        Assert.Empty(analyticsTypes
            .Where(static type => !IsAnalyticsLayoutPlacement(
                type.Namespace,
                typeof(IFeatureModule).IsAssignableFrom(type)))
            .Select(static type => type.FullName));
        Assert.False(IsAnalyticsLayoutPlacement(AnalyticsInternal, isFeatureModule: false));
        Assert.False(IsAnalyticsLayoutPlacement($"{AnalyticsNamespace}.Contracts", isFeatureModule: false));
        Assert.False(IsAnalyticsLayoutPlacement($"{AnalyticsInternal}.Reading", isFeatureModule: false));
        Assert.True(IsAnalyticsLayoutPlacement($"{AnalyticsInternal}.Http.Dashboard", isFeatureModule: false));
        Assert.Empty(FindProductRuleConventionViolations(ServerAssembly
            .GetTypes()
            .Where(static type => IsNamespaceWithin(type.Namespace, AnalyticsNamespace))));
    }

    /// <summary>
    /// Analytics reads the caller, the collection, the catalog, and jobs only through their
    /// published contracts.
    /// </summary>
    [Theory]
    [InlineData("Accounts")]
    [InlineData("Catalog")]
    [InlineData("Collection")]
    [InlineData("Operations")]
    public void AnalyticsNeverDependsOnAnotherFeaturesInternals(string feature)
    {
        var analytics = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(AnalyticsNamespace));
        Assert.NotEmpty(analytics.GetObjects(ServerArchitecture));
        Assert.NotEmpty(FeatureInternals(feature).GetObjects(ServerArchitecture));

        var rule = Types()
            .That()
            .Are(analytics)
            .Should()
            .NotDependOnAny(FeatureInternals(feature))
            .Because($"Analytics reaches {feature} only through its contracts");

        Assert.Empty(FailedSubjects(rule, ServerArchitecture, AllTypes));
    }

    /// <summary>
    /// Analytics publishes no contract and nothing depends on it: the composition root reaches its module only through reflection.
    /// </summary>
    [Fact]
    public void NothingDependsOnAnalytics()
    {
        var analytics = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(AnalyticsNamespace));
        Assert.NotEmpty(analytics.GetObjects(ServerArchitecture));
        Assert.DoesNotContain(
            ServerAssembly.GetTypes(),
            static type => IsNamespaceWithin(type.Namespace, $"{AnalyticsNamespace}.Contracts"));

        var rule = Types()
            .That()
            .AreNot(analytics)
            .Should()
            .NotDependOnAny(analytics)
            .Because("no other feature reads analytics data");

        Assert.Empty(FailedSubjects(rule, ServerArchitecture, AllTypes));
    }

    [Fact]
    public void PlaytestingInternalsFollowTheDesignLayout()
    {
        var playtestingTypes = ServerAssembly
            .GetTypes()
            .Where(static type => !type.IsNested && IsNamespaceWithin(type.Namespace, PlaytestingNamespace))
            .ToArray();

        Assert.NotEmpty(playtestingTypes);
        Assert.Empty(playtestingTypes
            .Where(static type => !IsPlaytestingLayoutPlacement(
                type.Namespace,
                typeof(IFeatureModule).IsAssignableFrom(type)))
            .Select(static type => type.FullName));
        Assert.False(IsPlaytestingLayoutPlacement(PlaytestingInternal, isFeatureModule: false));
        Assert.False(IsPlaytestingLayoutPlacement($"{PlaytestingNamespace}.Contracts", isFeatureModule: false));
        Assert.False(IsPlaytestingLayoutPlacement($"{PlaytestingInternal}.Simulation", isFeatureModule: false));
        Assert.True(IsPlaytestingLayoutPlacement($"{PlaytestingInternal}.Sessions", isFeatureModule: false));
        Assert.Empty(FindProductRuleConventionViolations(ServerAssembly
            .GetTypes()
            .Where(static type => IsNamespaceWithin(type.Namespace, PlaytestingNamespace))));
    }

    /// <summary>
    /// Playtesting reaches the caller, decks, and the catalog only through their published
    /// contracts, and never reads another feature's tables through its context.
    /// </summary>
    [Theory]
    [InlineData("Accounts")]
    [InlineData("Analytics")]
    [InlineData("Catalog")]
    [InlineData("Collection")]
    [InlineData("Decks")]
    [InlineData("Operations")]
    public void PlaytestingNeverDependsOnAnotherFeaturesInternals(string feature)
    {
        var playtesting = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(PlaytestingNamespace));
        Assert.NotEmpty(playtesting.GetObjects(ServerArchitecture));
        Assert.NotEmpty(FeatureInternals(feature).GetObjects(ServerArchitecture));

        var rule = Types()
            .That()
            .Are(playtesting)
            .Should()
            .NotDependOnAny(FeatureInternals(feature))
            .Because($"Playtesting reaches {feature} only through its contracts");

        Assert.Empty(FailedSubjects(rule, ServerArchitecture, AllTypes));
    }

    /// <summary>
    /// Playtesting publishes no contract and nothing depends on it: the composition root
    /// reaches its module only through reflection.
    /// </summary>
    [Fact]
    public void NothingDependsOnPlaytesting()
    {
        var playtesting = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(PlaytestingNamespace));
        Assert.NotEmpty(playtesting.GetObjects(ServerArchitecture));
        Assert.DoesNotContain(
            ServerAssembly.GetTypes(),
            static type => IsNamespaceWithin(type.Namespace, $"{PlaytestingNamespace}.Contracts"));

        var rule = Types()
            .That()
            .AreNot(playtesting)
            .Should()
            .NotDependOnAny(playtesting)
            .Because("no other feature reads playtesting state");

        Assert.Empty(FailedSubjects(rule, ServerArchitecture, AllTypes));
    }

    /// <summary>
    /// The mechanic glossary reaches the catalog only through the published mechanic support
    /// contract (add-mechanic-glossary design Decision 7): its read service takes that contract,
    /// and nothing in the glossary area depends on a Catalog internal.
    /// </summary>
    [Fact]
    public void TheGlossaryReachesTheCatalogOnlyThroughTheMechanicSupportContract()
    {
        var glossary = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern($"{PlaytestingInternal}.Glossary"));
        Assert.NotEmpty(glossary.GetObjects(ServerArchitecture));

        var rule = Types()
            .That()
            .Are(glossary)
            .Should()
            .NotDependOnAny(FeatureInternals("Catalog"))
            .Because("the glossary reads catalog coverage and examples only through ICatalogMechanicSupport");
        Assert.Empty(FailedSubjects(rule, ServerArchitecture, AllTypes));

        var support = ServerAssembly.GetType($"{FeatureNamespace}.Catalog.Contracts.ICatalogMechanicSupport", throwOnError: true)!;
        var reads = ServerAssembly.GetType($"{PlaytestingInternal}.Glossary.GlossaryReadService", throwOnError: true)!;
        var parameters = Assert.Single(reads.GetConstructors()).GetParameters().Select(static parameter => parameter.ParameterType).ToArray();
        Assert.Contains(support, parameters);
        Assert.All(
            parameters.Where(static type => IsNamespaceWithin(type.Namespace, $"{FeatureNamespace}.Catalog")),
            static type => Assert.True(IsNamespaceWithin(type.Namespace, $"{FeatureNamespace}.Catalog.Contracts"), type.FullName));
    }

    /// <summary>
    /// The catalog publishes the mechanic support contract and knows nothing of its consumer: no
    /// Catalog type, contract or internal, references a Playtesting type.
    /// </summary>
    [Fact]
    public void CatalogNeverDependsOnPlaytesting()
    {
        var catalog = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern($"{FeatureNamespace}.Catalog"));
        var playtesting = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(PlaytestingNamespace));
        Assert.NotEmpty(catalog.GetObjects(ServerArchitecture));
        Assert.NotEmpty(playtesting.GetObjects(ServerArchitecture));

        var rule = Types()
            .That()
            .Are(catalog)
            .Should()
            .NotDependOnAny(playtesting)
            .Because("the mechanic support contract is published for Playtesting, never shaped by it");

        Assert.Empty(FailedSubjects(rule, ServerArchitecture, AllTypes));
    }

    /// <summary>
    /// Sessions live in the memory of the one <c>web</c> process: the worker, <c>migrate</c>,
    /// and every one-shot mode register neither the session store nor anything else of the
    /// sessions area, so none of them can host a session.
    /// </summary>
    [Theory]
    [MemberData(nameof(NonWebRuntimeModes))]
    public void OnlyTheWebModeRegistersThePlaytestSessionStore(RuntimeMode mode)
    {
        Assert.NotNull(ServerAssembly.GetType($"{PlaytestingInternal}.Sessions.IPlaytestSessionStore`1"));

        var registered = PlaytestSessionsServices(new RuntimeModeRegistration(mode, DocumentGeneration: false));

        Assert.Empty(registered);
    }

    /// <summary>
    /// Once the session store exists, the <c>web</c> mode registers it, so the rule above is
    /// never satisfied by a store that no mode registers.
    /// </summary>
    [Fact]
    public void TheWebModeRegistersThePlaytestSessionStoreOnceItExists()
    {
        var storeContract = ServerAssembly.GetType($"{PlaytestingInternal}.Sessions.IPlaytestSessionStore`1", throwOnError: true)!;
        var stores = ServerAssembly
            .GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } &&
                           type.GetInterfaces().Any(contract => contract.IsGenericType &&
                                                                contract.GetGenericTypeDefinition() == storeContract))
            .Select(static type => (type.IsGenericType ? type.GetGenericTypeDefinition() : type).FullName!)
            .ToArray();

        var registered = PlaytestSessionsServices(new RuntimeModeRegistration(RuntimeMode.Web, DocumentGeneration: false));

        Assert.All(stores, store => Assert.Contains(store, registered));
    }

    public static TheoryData<RuntimeMode> NonWebRuntimeModes() =>
        [.. System.Enum.GetValues<RuntimeMode>().Where(static mode => mode != RuntimeMode.Web)];

    /// <summary>
    /// A feature context maps only its own tables, with one exception: the two banlist tables,
    /// which the Decks context (their owner, which reads them) and the Playtesting context (the
    /// insert-only writer) both map, and no other context does. Once the Playtesting context
    /// exists it maps exactly the two ruleset tables and the two banlist tables.
    /// </summary>
    [Fact]
    public void FeatureContextsShareOnlyTheBanlistTablesBetweenDecksAndPlaytesting()
    {
        var contexts = ServerAssembly
            .GetTypes()
            .Where(static type => typeof(DbContext).IsAssignableFrom(type) && !type.IsAbstract &&
                                  GetFeatureName(type.Namespace) is not null)
            .ToArray();
        Assert.Contains(contexts, static context => context.FullName == BanlistContexts[0]);

        var tablesByContext = contexts.ToDictionary(static context => context.FullName!, MappedTables, StringComparer.Ordinal);
        var shared = tablesByContext
            .SelectMany(static pair => pair.Value.Select(table => (Table: table, Context: pair.Key)))
            .GroupBy(static entry => entry.Table, StringComparer.Ordinal)
            .Where(static group => group.Count() > 1)
            .ToDictionary(
                static group => group.Key,
                static group => group.Select(static entry => entry.Context).Order(StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);

        Assert.Subset(BanlistTables.ToHashSet(StringComparer.Ordinal), shared.Keys.ToHashSet(StringComparer.Ordinal));
        Assert.All(shared.Values, static sharers => Assert.Equal(BanlistContexts, sharers));
        Assert.Superset(BanlistTables.ToHashSet(StringComparer.Ordinal), tablesByContext[BanlistContexts[0]].ToHashSet(StringComparer.Ordinal));

        if (tablesByContext.TryGetValue(BanlistContexts[1], out var playtestingTables))
        {
            Assert.Equal(
                ["mtg_banlist_entries", "mtg_banlist_snapshots", "mtg_rule_entries", "mtg_rule_texts", "mtg_rulesets"],
                playtestingTables.Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// Playtesting only ever inserts banlist rows: outside the context's own mapping, only a
    /// type in the <c>Banlists</c> area touches a banlist entity type, and only by building
    /// rows and adding them to the context; no LINQ query, <c>Find</c>, <c>Update</c>,
    /// <c>Remove</c>, attach, or raw SQL reaches either banlist table. Every banlist read goes
    /// through the published Decks reader.
    /// </summary>
    [Fact]
    public void PlaytestingOnlyInsertsBanlistRows()
    {
        var playtestingTypes = ServerAssembly
            .GetTypes()
            .Where(static type => IsNamespaceWithin(type.Namespace, PlaytestingNamespace))
            .ToArray();
        var entityTypes = playtestingTypes
            .Where(static type => typeof(DbContext).IsAssignableFrom(type) && !type.IsAbstract)
            .SelectMany(BanlistEntityTypes)
            .ToHashSet();

        var violations = FindBanlistUseViolations(
            playtestingTypes,
            entityTypes,
            static owner => IsNamespaceWithin(owner.Namespace, $"{PlaytestingInternal}.Banlists"),
            static owner => IsNamespaceWithin(owner.Namespace, $"{PlaytestingInternal}.Persistence") && IsEntityMapping(owner));

        Assert.Empty(violations);
    }

    [Fact]
    public void BanlistUseProbesAreRejected()
    {
        var probeTypes = NestedTypes(typeof(BanlistUseProbe)).Prepend(typeof(BanlistUseProbe)).ToArray();

        var violations = FindBanlistUseViolations(
            probeTypes,
            [typeof(BanlistUseProbe.ProbeBanlistRow)],
            static owner => owner.Name.EndsWith("Writer", StringComparison.Ordinal),
            IsEntityMapping);

        Assert.Equal(
            [
                "DetachedWriter calls DbContext.Find",
                "DetachedWriter calls DbContext.Remove",
                "DetachedWriter calls DbContext.Update",
                "FindingWriter calls DbSet`1.Find",
                "ListingWriter calls Enumerable.ToList",
                "ListingWriter calls List`1..ctor",
                "ListingWriter calls List`1.AddRange",
                "MappingNeighbour calls Expression.Lambda",
                "MappingNeighbour calls ProbeContext.get_Rows",
                "MappingNeighbour calls Queryable.Any",
                "MappingNeighbour calls Queryable.Where",
                "QueryingWriter calls Expression.Lambda",
                "QueryingWriter calls Queryable.Count",
                "QueryingWriter calls Queryable.Where",
                "RawSqlWriter queries mtg_banlist_entries",
                "RemovingWriter calls DbContext.Remove",
                "UpdatingWriter calls DbSet`1.Update",
                "Viewer calls DbSet`1.Add",
                "Viewer calls ProbeBanlistRow..ctor",
                "Viewer calls ProbeBanlistRow.get_Id",
                "Viewer calls ProbeContext.get_Rows"
            ],
            violations);
    }

    /// <summary>Catalog never depends on Collection: the dependency runs one way.</summary>
    [Fact]
    public void CatalogNeverDependsOnCollection()
    {
        var catalog = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(CatalogNamespace));
        var collection = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(CollectionNamespace));
        Assert.NotEmpty(collection.GetObjects(ServerArchitecture));

        var rule = Types()
            .That()
            .Are(catalog)
            .Should()
            .NotDependOnAny(collection)
            .Because("Collection consumes catalog contracts; Catalog knows nothing of Collection");

        Assert.Empty(FailedSubjects(rule, ServerArchitecture, AllTypes));
    }

    /// <summary>
    /// Operations owns no product rules: Catalog declares its kinds through the Operations contracts, never the
    /// reverse.
    /// </summary>
    [Fact]
    public void OperationsNeverDependsOnCatalog()
    {
        var operations = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(OperationsNamespace));
        var catalog = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(CatalogNamespace));
        Assert.NotEmpty(operations.GetObjects(ServerArchitecture));
        Assert.NotEmpty(catalog.GetObjects(ServerArchitecture));

        var rule = Types()
            .That()
            .Are(operations)
            .Should()
            .NotDependOnAny(catalog)
            .Because("Catalog supplies its job kinds and recoverable-kind list to Operations");

        Assert.Empty(FailedSubjects(rule, ServerArchitecture, AllTypes));
    }

    /// <summary>
    /// Quartz.NET is an Operations implementation detail: every other
    /// feature and the infrastructure reach durable jobs only through the Operations contracts.
    /// </summary>
    [Fact]
    public void OnlyOperationsInternalsUseQuartz()
    {
        var quartz = Types(true)
            .That()
            .ResideInNamespaceMatching(@"^Quartz(?:\..*)?$");
        Assert.NotEmpty(quartz.GetObjects(ServerArchitecture));

        var rule = Types()
            .That()
            .DoNotResideInNamespaceMatching(NamespacePattern($"{OperationsNamespace}.Internal"))
            .Should()
            .NotDependOnAny(quartz)
            .Because("other code schedules work only through the Operations contracts");

        Assert.Empty(FailedSubjects(rule, ServerArchitecture, AllTypes));
    }

    /// <summary>
    /// Operations reads the clock only through the injected <see cref="TimeProvider"/>,
    /// so the failure-injection suite can drive it on a fake clock.
    /// </summary>
    [Fact]
    public void OperationsReadsTheClockOnlyThroughTimeProvider()
    {
        var operationsTypes = ServerAssembly
            .GetTypes()
            .Where(static type => IsNamespaceWithin(type.Namespace, OperationsNamespace))
            .ToArray();

        Assert.NotEmpty(operationsTypes);
        Assert.Empty(FindAmbientClockReads(operationsTypes));
    }

    /// <summary>
    /// Catalog presentation reads the date through the injected <see cref="TimeProvider"/>,
    /// so no Catalog method body, including lambdas, local functions,
    /// and async state machines, calls an ambient clock getter.
    /// </summary>
    [Fact]
    public void CatalogReadsTheClockOnlyThroughTimeProvider()
    {
        var catalogTypes = ServerAssembly
            .GetTypes()
            .Where(static type => IsNamespaceWithin(type.Namespace, CatalogNamespace))
            .ToArray();

        Assert.NotEmpty(catalogTypes);
        Assert.Empty(FindAmbientClockReads(catalogTypes));
    }

    [Fact]
    public void AmbientClockProbesAreRejected()
    {
        var probeTypes = typeof(AmbientClockProbe)
            .GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
            .Prepend(typeof(AmbientClockProbe));

        var violations = FindAmbientClockReads(probeTypes);

        Assert.Equal(3, violations.Length);
        Assert.Equal(
            ["DateTime.Now", "DateTime.UtcNow", "DateTimeOffset.Now"],
            violations
                .Select(static violation => violation[(violation.LastIndexOf(' ') + 1)..])
                .Order(StringComparer.Ordinal));
        Assert.DoesNotContain(
            violations,
            static violation => violation.Contains(nameof(AmbientClockProbe.Injected), StringComparison.Ordinal));
    }

    /// <summary>
    /// Decks never queries a Catalog or Collection table: no string literal compiled into a
    /// Decks type (method bodies, lambdas, async state machines, initializers, and constants)
    /// names a <c>catalog_</c>- or <c>collection_</c>-prefixed table, or a table of the Catalog
    /// or Collection shape, where a statement reads, writes, or locks it.
    /// </summary>
    [Fact]
    public void DecksSqlNeverQueriesCatalogOrCollectionTables()
    {
        var decksTypes = ServerAssembly
            .GetTypes()
            .Where(static type => IsNamespaceWithin(type.Namespace, DecksNamespace))
            .ToArray();
        var foreignTables = ForeignShapeTables();

        // The scan reads the deck statements themselves.
        var queried = StringLiterals(decksTypes)
            .SelectMany(static literal => QueriedTable.Matches(literal.Text))
            .Select(static match => match.Groups["table"].Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Superset(new HashSet<string>(["decks", "deck_entries", "deck_commanders"], StringComparer.OrdinalIgnoreCase), queried);
        Assert.Contains("cards", foreignTables);
        Assert.Contains("catalog_oracle_cards", foreignTables);

        Assert.Empty(FindForeignTableQueries(decksTypes, foreignTables));
    }

    [Fact]
    public void ForeignTableQueryProbesAreRejected()
    {
        var probeTypes = NestedTypes(typeof(ForeignTableQueryProbe)).Prepend(typeof(ForeignTableQueryProbe));

        var violations = FindForeignTableQueries(probeTypes, ForeignShapeTables());

        Assert.Equal(
            ["cards", "catalog_imports", "catalog_oracle_cards", "catalog_prints", "catalog_sets", "collection_copies"],
            violations
                .Select(static violation => violation[(violation.LastIndexOf(' ') + 1)..])
                .Order(StringComparer.Ordinal));
        Assert.DoesNotContain(
            violations,
            static violation => violation.Contains(nameof(ForeignTableQueryProbe.Allowed), StringComparison.Ordinal));
    }

    /// <summary>Every string literal compiled into <paramref name="assembly"/> (the metadata user-string heap).</summary>
    private static string[] UserStrings(ReflectionAssembly assembly)
    {
        using var stream = File.OpenRead(assembly.Location);
        using var portable = new PEReader(stream);
        var metadata = portable.GetMetadataReader();
        var literals = new List<string>();
        if (metadata.GetHeapSize(HeapIndex.UserString) <= 1)
        {
            return [];
        }

        for (var handle = MetadataTokens.UserStringHandle(1); !handle.IsNil; handle = metadata.GetNextHandle(handle))
        {
            literals.Add(metadata.GetUserString(handle));
        }

        return [.. literals];
    }

    private static bool AllTypes(string fullName) => true;

    private static bool IsProbeSubject(string fullName)
    {
        // The probe architecture also loads the test classes, which name probe types.
        return fullName.StartsWith("Grimoire.Server.", StringComparison.Ordinal) &&
               !fullName.StartsWith("Grimoire.Server.Tests.", StringComparison.Ordinal);
    }

    private static GivenTypesConjunction FeatureInternals(string featureName)
    {
        return Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern($"{FeatureNamespace}.{featureName}.Internal"));
    }

    private static GivenTypesConjunction ExternalTo(string featureName)
    {
        return Types()
            .That()
            .DoNotResideInNamespaceMatching(NamespacePattern($"{FeatureNamespace}.{featureName}"));
    }

    private static GivenTypesConjunction InfrastructureTypes()
    {
        return Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(InfrastructureNamespace));
    }

    private static GivenTypesConjunction AllFeatureInternals()
    {
        return Types()
            .That()
            .ResideInNamespaceMatching(
                $"^{Regex.Escape(FeatureNamespace)}\\.[^.]+\\.Internal(?:\\..*)?$");
    }

    private static string[] FindFeatureBoundaryViolations(
        Architecture architecture,
        IEnumerable<string> featureNames,
        Func<string, bool> inScope)
    {
        var violations = new List<string>();

        foreach (var featureName in featureNames)
        {
            var contracts = Types()
                .That()
                .ResideInNamespaceMatching(
                    NamespacePattern($"{FeatureNamespace}.{featureName}.Contracts"));
            var externalBoundaryRule = Types()
                .That()
                .Are(ExternalTo(featureName))
                .Should()
                .NotDependOnAny(FeatureInternals(featureName))
                .Because($"{featureName} implementation is internal to that feature");
            var contractPurityRule = Types()
                .That()
                .Are(contracts)
                .Should()
                .NotDependOnAny(FeatureInternals(featureName))
                .Because($"{featureName} contracts cannot expose internal implementation");

            violations.AddRange(FailedSubjects(externalBoundaryRule, architecture, inScope)
                .Select(subject => $"{featureName} internal referenced by: {subject}"));
            // A feature with no contract types yet (one that only registers internal
            // services) cannot leak through them; evaluating the rule would report the
            // empty subject set rather than a dependency.
            if (contracts.GetObjects(architecture).Any())
            {
                violations.AddRange(FailedSubjects(contractPurityRule, architecture, inScope)
                    .Select(subject => $"{featureName} contract exposes internal: {subject}"));
            }
        }

        return [.. violations.Order(StringComparer.Ordinal)];
    }

    private static string[] FindInfrastructureViolations(
        Architecture architecture,
        Func<string, bool> inScope)
    {
        var rule = Types()
            .That()
            .Are(InfrastructureTypes())
            .Should()
            .NotDependOnAny(AllFeatureInternals())
            .Because("infrastructure is an adapter boundary, not a feature implementation");

        return [.. FailedSubjects(rule, architecture, inScope).Order(StringComparer.Ordinal)];
    }

    private static IEnumerable<string> FailedSubjects(
        TypesShouldConjunctionWithDescription rule,
        Architecture architecture,
        Func<string, bool> inScope)
    {
        return rule
            .Evaluate(architecture)
            .Where(static result => !result.Passed)
            .Select(static result => result.EvaluatedObject is IHasName subject
                ? subject.FullName
                : "<no subject>")
            .Where(inScope)
            .Distinct(StringComparer.Ordinal);
    }

    /// <summary>
    /// Infrastructure may declare only the platform context; every other
    /// DbContext is a feature's persistence mapping and lives beneath that feature's
    /// <c>Internal</c> namespace.
    /// </summary>
    private static string[] FindDbContextPlacementViolations(IEnumerable<ReflectionType> contexts)
    {
        return contexts
            .Where(static type =>
            {
                if (type == typeof(PlatformDbContext))
                {
                    return false;
                }

                var featureName = GetFeatureName(type.Namespace);
                return featureName is null ||
                       !IsNamespaceWithin(type.Namespace, $"{FeatureNamespace}.{featureName}.Internal");
            })
            .Select(static type => type.FullName ?? type.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Contracts a feature publishes for other features to implement: a subscriber lives in
    /// its own feature's internals.
    /// </summary>
    private static readonly HashSet<string?> ObserverContracts =
    [
        $"{FeatureNamespace}.Collection.Contracts.ICollectionMutationObserver"
    ];

    /// <summary>
    /// A feature's contract interface is implemented only inside that feature's
    /// <c>Internal</c> namespace, or for an observer contract inside the subscribing feature's,
    /// so its rules cannot drift into infrastructure.
    /// </summary>
    private static string[] FindContractImplementationViolations(IEnumerable<ReflectionType> types)
    {
        var candidates = types.ToArray();
        var contractInterfaces = candidates
            .Where(static type => type.IsInterface && IsFeatureContract(type.Namespace));

        return contractInterfaces
            .SelectMany(contract => candidates
                .Where(type =>
                    type is { IsClass: true, IsAbstract: false } &&
                    contract.IsAssignableFrom(type) &&
                    !IsNamespaceWithin(
                        type.Namespace,
                        $"{FeatureNamespace}.{GetFeatureName(contract.Namespace)}.Internal") &&
                    !(ObserverContracts.Contains(contract.FullName) &&
                        GetFeatureName(type.Namespace) is { } observer &&
                        IsNamespaceWithin(type.Namespace, $"{FeatureNamespace}.{observer}.Internal"))))
            .Select(static type => type.FullName ?? type.Name)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static string[] DiscoverFeatureNames(ReflectionAssembly assembly)
    {
        return assembly
            .GetTypes()
            .Select(static type => GetFeatureName(type.Namespace))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static string[] FindFeaturePlacementViolations(IEnumerable<ReflectionType> types)
    {
        return types
            .Where(static type => GetFeatureName(type.Namespace) is not null)
            .Where(static type =>
            {
                var featureName = GetFeatureName(type.Namespace)!;
                var featureRoot = $"{FeatureNamespace}.{featureName}";

                return !IsNamespaceWithin(type.Namespace, $"{featureRoot}.Contracts") &&
                       !IsNamespaceWithin(type.Namespace, $"{featureRoot}.Internal");
            })
            .Select(static type => type.FullName ?? type.Name)
            .ToArray();
    }

    private static string[] FindProductRuleConventionViolations(IEnumerable<ReflectionType> types)
    {
        var violations = new List<string>();

        foreach (var type in types.Where(static type => type.IsClass && !type.IsAbstract))
        {
            var hasProductRuleName = type.Name.EndsWith(ProductRuleSuffix, StringComparison.Ordinal);
            var hasProductRuleMarker = typeof(IProductRule).IsAssignableFrom(type);

            if (hasProductRuleName && !hasProductRuleMarker)
            {
                violations.Add($"{type.FullName} must implement {nameof(IProductRule)}.");
            }

            if (!hasProductRuleMarker)
            {
                continue;
            }

            if (!hasProductRuleName)
            {
                violations.Add($"{type.FullName} must end in {ProductRuleSuffix}.");
            }

            var featureName = GetFeatureName(type.Namespace);
            var expectedNamespace = featureName is null
                ? null
                : $"{FeatureNamespace}.{featureName}.Internal.Rules";

            if (expectedNamespace is null || !IsNamespaceWithin(type.Namespace, expectedNamespace))
            {
                violations.Add($"{type.FullName} must live beneath a feature Internal.Rules namespace.");
            }

            if (IsNamespaceWithin(type.Namespace, InfrastructureNamespace))
            {
                violations.Add($"{type.FullName} places a product rule in infrastructure.");
            }
        }

        return [.. violations];
    }

    private static bool IsCollectionLayoutPlacement(string? namespaceName, bool isFeatureModule)
    {
        if (namespaceName is not null && namespaceName.Equals(CollectionInternal, StringComparison.Ordinal))
        {
            return isFeatureModule;
        }

        return CollectionInternalAreas.Any(area => IsNamespaceWithin(namespaceName, $"{CollectionInternal}.{area}"));
    }

    private static bool IsDecksLayoutPlacement(string? namespaceName, bool isFeatureModule)
    {
        if (namespaceName is not null && namespaceName.Equals(DecksInternal, StringComparison.Ordinal))
        {
            return isFeatureModule;
        }

        return DecksInternalAreas.Any(area => IsNamespaceWithin(namespaceName, $"{DecksInternal}.{area}"));
    }

    private static bool IsAnalyticsLayoutPlacement(string? namespaceName, bool isFeatureModule)
    {
        if (namespaceName is not null && namespaceName.Equals(AnalyticsInternal, StringComparison.Ordinal))
        {
            return isFeatureModule;
        }

        return AnalyticsInternalAreas.Any(area => IsNamespaceWithin(namespaceName, $"{AnalyticsInternal}.{area}"));
    }

    private static bool IsPlaytestingLayoutPlacement(string? namespaceName, bool isFeatureModule)
    {
        if (namespaceName is not null && namespaceName.Equals(PlaytestingInternal, StringComparison.Ordinal))
        {
            return isFeatureModule;
        }

        return PlaytestingInternalAreas.Any(area => IsNamespaceWithin(namespaceName, $"{PlaytestingInternal}.{area}"));
    }

    /// <summary>
    /// The service registrations of the playtesting sessions area that the playtesting module
    /// makes for <paramref name="mode"/>: any service or implementation in that area.
    /// </summary>
    private static string[] PlaytestSessionsServices(RuntimeModeRegistration mode)
    {
        var moduleType = ServerAssembly.GetType($"{PlaytestingInternal}.PlaytestingModule", throwOnError: true)!;
        var module = (IFeatureModule)Activator.CreateInstance(moduleType, nonPublic: true)!;
        var services = new ServiceCollection();
        services.AddSingleton(mode);
        module.AddServices(services);

        return services
            .Where(static descriptor => descriptor.ServiceType != typeof(RuntimeModeRegistration))
            .SelectMany(static descriptor => new[]
            {
                descriptor.ServiceType,
                descriptor.IsKeyedService ? descriptor.KeyedImplementationType : descriptor.ImplementationType,
                descriptor.IsKeyedService ? descriptor.KeyedImplementationInstance?.GetType() : descriptor.ImplementationInstance?.GetType()
            })
            .OfType<ReflectionType>()
            .SelectMany(ExpandType)
            .Where(static type => IsNamespaceWithin(type.Namespace, $"{PlaytestingInternal}.Sessions"))
            .Select(static type => (type.IsGenericType ? type.GetGenericTypeDefinition() : type).FullName ?? type.Name)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>A context's model, built on the PostgreSQL provider without connecting.</summary>
    private static Microsoft.EntityFrameworkCore.Metadata.IModel BuildModel(ReflectionType contextType)
    {
        var builder = (DbContextOptionsBuilder)Activator.CreateInstance(typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType))!;
        builder.UseNpgsql("Host=architecture.invalid;Database=architecture");
        using var context = (DbContext)Activator.CreateInstance(contextType, builder.Options)!;
        return context.Model;
    }

    /// <summary>The unqualified names of the tables a context maps.</summary>
    private static string[] MappedTables(ReflectionType contextType) =>
        [.. BuildModel(contextType)
            .GetEntityTypes()
            .Select(static entity => entity.GetTableName())
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)];

    /// <summary>The entity types a context maps onto the two banlist tables.</summary>
    private static IEnumerable<ReflectionType> BanlistEntityTypes(ReflectionType contextType) =>
        BuildModel(contextType)
            .GetEntityTypes()
            .Where(static entity => BanlistTables.Contains(entity.GetTableName(), StringComparer.Ordinal))
            .Select(static entity => entity.ClrType);

    /// <summary>A context or an entity type configuration: the only mapping code.</summary>
    private static bool IsEntityMapping(ReflectionType owner) =>
        typeof(DbContext).IsAssignableFrom(owner) ||
        owner.GetInterfaces().Any(static contract => contract.IsGenericType &&
                                                     contract.GetGenericTypeDefinition() == typeof(IEntityTypeConfiguration<>));

    /// <summary>
    /// A member of <see cref="List{T}"/> the writer may build rows with: the empty or sized
    /// constructor, <c>Add</c>, <c>Count</c>, and enumeration. Members that take a sequence,
    /// which could drain a context's set, are not among them.
    /// </summary>
    private static bool IsRowListBuild(ReflectionType declaring, MethodBase callee)
    {
        if (!declaring.IsGenericType)
        {
            return false;
        }

        if (declaring.DeclaringType is { IsGenericType: true } outer && outer.GetGenericTypeDefinition() == typeof(List<>))
        {
            return true;
        }

        return declaring.GetGenericTypeDefinition() == typeof(List<>) &&
               (callee is ConstructorInfo constructor
                   ? constructor.GetParameters().All(static parameter => parameter.ParameterType == typeof(int))
                   : callee.Name is "Add" or "get_Count" or "GetEnumerator");
    }

    /// <summary>
    /// Every use of a banlist entity type outside the mapping and the insert-only writer:
    /// each member a method body references whose declaring type or generic arguments involve
    /// an entity type, unless the owner is the mapping, or the owner is the writer and the
    /// member builds a row, reads a context's set, or adds to it; and each string literal that
    /// names a banlist table where a statement queries it, other than a grant.
    /// </summary>
    private static string[] FindBanlistUseViolations(
        IEnumerable<ReflectionType> types,
        IReadOnlyCollection<ReflectionType> entityTypes,
        Func<ReflectionType, bool> isWriter,
        Func<ReflectionType, bool> isMapping)
    {
        const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic |
                                      BindingFlags.Instance | BindingFlags.Static |
                                      BindingFlags.DeclaredOnly;
        var violations = new SortedSet<string>(StringComparer.Ordinal);
        var typeList = types.ToArray();

        foreach (var type in typeList)
        {
            var owner = type;
            while (owner.DeclaringType is not null && IsCompilerGenerated(owner))
            {
                owner = owner.DeclaringType;
            }

            if (isMapping(owner) || entityTypes.Contains(owner))
            {
                continue;
            }

            var methods = type.GetMethods(declared).Cast<MethodBase>().Concat(type.GetConstructors(declared));
            foreach (var method in methods)
            {
                var il = method.GetMethodBody()?.GetILAsByteArray();
                if (il is null)
                {
                    continue;
                }

                foreach (var token in MethodTokens(il))
                {
                    MethodBase? callee;
                    try
                    {
                        callee = method.Module.ResolveMethod(
                            token,
                            type.IsGenericType ? type.GetGenericArguments() : null,
                            method.IsGenericMethod ? method.GetGenericArguments() : null);
                    }
                    catch (ArgumentException)
                    {
                        continue;
                    }

                    if (callee?.DeclaringType is not { } declaring)
                    {
                        continue;
                    }

                    var tracks = typeof(DbContext).IsAssignableFrom(declaring) ||
                                 declaring is { IsGenericType: true } && declaring.GetGenericTypeDefinition() == typeof(DbSet<>);
                    if (tracks && !callee.IsGenericMethod &&
                        (ChangeTrackingMethods.Contains(callee.Name, StringComparer.Ordinal) ||
                         callee.Name is "Find" or "FindAsync" && typeof(DbContext).IsAssignableFrom(declaring)))
                    {
                        violations.Add($"{owner.Name} calls {declaring.Name}.{callee.Name}");
                        continue;
                    }

                    var involved = ExpandType(declaring)
                        .Concat(callee.IsGenericMethod ? callee.GetGenericArguments().SelectMany(ExpandType) : [])
                        .Concat(callee is MethodInfo info ? ExpandType(info.ReturnType) : []);
                    if (!involved.Any(entityTypes.Contains))
                    {
                        continue;
                    }

                    var builds = entityTypes.Contains(declaring);
                    var readsSet = callee is MethodInfo { IsSpecialName: true } getter &&
                                   getter.Name.StartsWith("get_", StringComparison.Ordinal) &&
                                   typeof(DbContext).IsAssignableFrom(declaring);
                    var adds = BanlistInsertMethods.Contains(callee.Name, StringComparer.Ordinal) &&
                               (typeof(DbContext).IsAssignableFrom(declaring) ||
                                declaring is { IsGenericType: true } && declaring.GetGenericTypeDefinition() == typeof(DbSet<>));
                    if (!isWriter(owner) || !(builds || readsSet || adds || IsRowListBuild(declaring, callee)))
                    {
                        violations.Add($"{owner.Name} calls {declaring.Name}.{callee.Name}");
                    }
                }
            }
        }

        foreach (var (type, _, text) in StringLiterals(typeList))
        {
            var statement = text.TrimStart();
            if (statement.StartsWith("GRANT ", StringComparison.OrdinalIgnoreCase) ||
                statement.StartsWith("REVOKE ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var owner = type;
            while (owner.DeclaringType is not null && IsCompilerGenerated(owner))
            {
                owner = owner.DeclaringType;
            }

            foreach (Match match in QueriedTable.Matches(text))
            {
                var table = match.Groups["table"].Value;
                if (BanlistTables.Contains(table, StringComparer.OrdinalIgnoreCase))
                {
                    violations.Add($"{owner.Name} queries {table}");
                }
            }
        }

        return [.. violations];
    }

    private static bool IsCompilerGenerated(ReflectionType type) =>
        type.Name.StartsWith('<') ||
        type.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), inherit: false);

    private static bool IsCatalogLayoutPlacement(string? namespaceName, bool isFeatureModule)
    {
        if (namespaceName is not null && namespaceName.Equals(CatalogInternal, StringComparison.Ordinal))
        {
            return isFeatureModule;
        }

        return CatalogInternalAreas.Any(area => IsNamespaceWithin(namespaceName, $"{CatalogInternal}.{area}")) ||
               IsCatalogSupportArea(namespaceName);
    }

    /// <summary>
    /// Whether <paramref name="namespaceName"/> is within a Catalog internal area named
    /// <c>&lt;Consumer&gt;Support</c>, with a non-empty consumer name.
    /// </summary>
    private static bool IsCatalogSupportArea(string? namespaceName)
    {
        if (namespaceName is null || !namespaceName.StartsWith($"{CatalogInternal}.", StringComparison.Ordinal))
        {
            return false;
        }

        var area = namespaceName[(CatalogInternal.Length + 1)..].Split('.')[0];
        return area.Length > CatalogSupportAreaSuffix.Length &&
               area.EndsWith(CatalogSupportAreaSuffix, StringComparison.Ordinal);
    }

    /// <summary>
    /// Each reference, from a type outside a feature, to a type beneath that feature's
    /// <c>Internal</c> namespace, as <c>{feature} internal referenced by: {outermost type}</c>.
    /// </summary>
    private static string[] FindFeatureInternalReferences(IEnumerable<ReflectionType> types, IReadOnlyCollection<string> featureNames)
    {
        const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic |
                                      BindingFlags.Instance | BindingFlags.Static |
                                      BindingFlags.DeclaredOnly;
        var violations = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var type in types)
        {
            var owner = type;
            while (owner.DeclaringType is not null)
            {
                owner = owner.DeclaringType;
            }

            var ownerFeature = GetFeatureName(owner.Namespace);
            var referenced = new List<ReflectionType>();
            if (type.BaseType is { } baseType)
            {
                referenced.Add(baseType);
            }

            referenced.AddRange(type.GetInterfaces());
            referenced.AddRange(type.GetFields(declared).Select(static field => field.FieldType));
            referenced.AddRange(type.GetProperties(declared).Select(static property => property.PropertyType));

            var methods = type.GetMethods(declared).Cast<MethodBase>().Concat(type.GetConstructors(declared));
            foreach (var method in methods)
            {
                if (method is MethodInfo info)
                {
                    referenced.Add(info.ReturnType);
                }

                referenced.AddRange(method.GetParameters().Select(static parameter => parameter.ParameterType));
                var body = method.GetMethodBody();
                if (body is null)
                {
                    continue;
                }

                referenced.AddRange(body.LocalVariables.Select(static local => local.LocalType));
                foreach (var token in MemberTokens(body.GetILAsByteArray()!))
                {
                    MemberInfo? member;
                    try
                    {
                        member = method.Module.ResolveMember(
                            token,
                            type.IsGenericType ? type.GetGenericArguments() : null,
                            method.IsGenericMethod ? method.GetGenericArguments() : null);
                    }
                    catch (ArgumentException)
                    {
                        continue;
                    }

                    switch (member)
                    {
                        case ReflectionType operand:
                            referenced.Add(operand);
                            break;
                        case FieldInfo field:
                            referenced.Add(field.DeclaringType!);
                            referenced.Add(field.FieldType);
                            break;
                        case MethodBase callee:
                            if (callee.DeclaringType is { } declaringType)
                            {
                                referenced.Add(declaringType);
                            }

                            if (callee.IsGenericMethod)
                            {
                                referenced.AddRange(callee.GetGenericArguments());
                            }

                            break;
                    }
                }
            }

            foreach (var reference in referenced.SelectMany(ExpandType))
            {
                var referencedFeature = GetFeatureName(reference.Namespace);
                if (referencedFeature is not null &&
                    referencedFeature != ownerFeature &&
                    featureNames.Contains(referencedFeature) &&
                    IsNamespaceWithin(reference.Namespace, $"{FeatureNamespace}.{referencedFeature}.Internal"))
                {
                    violations.Add($"{referencedFeature} internal referenced by: {owner.FullName}");
                }
            }
        }

        return [.. violations];
    }

    /// <summary>A type with its element type and generic arguments, recursively.</summary>
    private static IEnumerable<ReflectionType> ExpandType(ReflectionType type)
    {
        yield return type;
        if (type.HasElementType)
        {
            foreach (var element in ExpandType(type.GetElementType()!))
            {
                yield return element;
            }
        }

        if (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            foreach (var argument in type.GetGenericArguments().SelectMany(ExpandType))
            {
                yield return argument;
            }
        }
    }

    /// <summary>Every type, field, method, and member-token operand in <paramref name="il"/>.</summary>
    private static IEnumerable<int> MemberTokens(byte[] il)
    {
        var offset = 0;
        while (offset < il.Length)
        {
            var opCode = il[offset] == 0xFE
                ? TwoByteOpCodes[il[offset + 1]]
                : OneByteOpCodes[il[offset]];
            offset += opCode.Size;

            switch (opCode.OperandType)
            {
                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                    yield return BitConverter.ToInt32(il, offset);
                    offset += 4;
                    break;
                case OperandType.InlineSwitch:
                    offset += 4 + (4 * BitConverter.ToInt32(il, offset));
                    break;
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    offset += 1;
                    break;
                case OperandType.InlineVar:
                    offset += 2;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    offset += 8;
                    break;
                default:
                    offset += 4;
                    break;
            }
        }
    }

    /// <summary>
    /// Scans each method body's IL for a call, or any other method-token operand, that
    /// resolves to an ambient clock getter.
    /// </summary>
    private static string[] FindAmbientClockReads(IEnumerable<ReflectionType> types)
    {
        const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic |
                                      BindingFlags.Instance | BindingFlags.Static |
                                      BindingFlags.DeclaredOnly;
        var violations = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var type in types)
        {
            var methods = type.GetMethods(declared)
                .Cast<MethodBase>()
                .Concat(type.GetConstructors(declared));

            foreach (var method in methods)
            {
                var il = method.GetMethodBody()?.GetILAsByteArray();
                if (il is null)
                {
                    continue;
                }

                foreach (var token in MethodTokens(il))
                {
                    MethodBase? callee;
                    try
                    {
                        callee = method.Module.ResolveMethod(
                            token,
                            type.IsGenericType ? type.GetGenericArguments() : null,
                            method.IsGenericMethod ? method.GetGenericArguments() : null);
                    }
                    catch (ArgumentException)
                    {
                        continue;
                    }

                    if (callee?.DeclaringType is { } declaringType &&
                        AmbientClockGetters.Contains((declaringType, callee.Name)))
                    {
                        violations.Add($"{type.FullName}.{method.Name} reads {declaringType.Name}.{callee.Name[4..]}");
                    }
                }
            }
        }

        return [.. violations];
    }

    /// <summary>
    /// The unqualified table names of the Catalog and Collection shapes, read from the
    /// application's own shape types.
    /// </summary>
    private static HashSet<string> ForeignShapeTables()
    {
        var catalogShape = ServerAssembly.GetType($"{CatalogInternal}.Persistence.CatalogShape", throwOnError: true)!;
        var collectionShape = ServerAssembly.GetType($"{CollectionInternal}.Persistence.CollectionShape", throwOnError: true)!;
        var catalogTables = (IEnumerable<string>)catalogShape
            .GetProperty("QualifiedTableNames", BindingFlags.Public | BindingFlags.Static)!
            .GetValue(null)!;
        var collectionTable = (string)collectionShape
            .GetField("QualifiedTableName", BindingFlags.Public | BindingFlags.Static)!
            .GetRawConstantValue()!;

        return catalogTables
            .Append(collectionTable)
            .Select(static qualified => qualified[(qualified.LastIndexOf('.') + 1)..])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Each string literal in <paramref name="types"/> that names a foreign table where a statement queries it.</summary>
    private static string[] FindForeignTableQueries(IEnumerable<ReflectionType> types, HashSet<string> foreignTables)
    {
        var violations = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (type, member, text) in StringLiterals(types))
        {
            foreach (Match match in QueriedTable.Matches(text))
            {
                var table = match.Groups["table"].Value;
                if (foreignTables.Contains(table) ||
                    ForeignTablePrefixes.Any(prefix => table.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                {
                    violations.Add($"{type.FullName}.{member} queries {table}");
                }
            }
        }

        return [.. violations];
    }

    /// <summary>
    /// Every string constant declared by, and every <c>ldstr</c> operand in a method body of,
    /// each type in <paramref name="types"/>.
    /// </summary>
    private static IEnumerable<(ReflectionType Type, string Member, string Text)> StringLiterals(IEnumerable<ReflectionType> types)
    {
        const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic |
                                      BindingFlags.Instance | BindingFlags.Static |
                                      BindingFlags.DeclaredOnly;
        foreach (var type in types)
        {
            foreach (var field in type.GetFields(declared).Where(static field => field.IsLiteral && field.FieldType == typeof(string)))
            {
                if (field.GetRawConstantValue() is string constant)
                {
                    yield return (type, field.Name, constant);
                }
            }

            var methods = type.GetMethods(declared)
                .Cast<MethodBase>()
                .Concat(type.GetConstructors(declared))
                .Append(type.TypeInitializer)
                .OfType<MethodBase>()
                .Distinct();
            foreach (var method in methods)
            {
                var il = method.GetMethodBody()?.GetILAsByteArray();
                if (il is null)
                {
                    continue;
                }

                foreach (var token in InlineTokens(il, OperandType.InlineString))
                {
                    yield return (type, method.Name, method.Module.ResolveString(token));
                }
            }
        }
    }

    private static IEnumerable<ReflectionType> NestedTypes(ReflectionType type) =>
        type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
            .SelectMany(static nested => NestedTypes(nested).Prepend(nested));

    private static IEnumerable<int> MethodTokens(byte[] il) => InlineTokens(il, OperandType.InlineMethod);

    /// <summary>The four-byte token operand of every instruction whose operand type is <paramref name="operandType"/>.</summary>
    private static IEnumerable<int> InlineTokens(byte[] il, OperandType operandType)
    {
        var offset = 0;
        while (offset < il.Length)
        {
            var opCode = il[offset] == 0xFE
                ? TwoByteOpCodes[il[offset + 1]]
                : OneByteOpCodes[il[offset]];
            offset += opCode.Size;

            if (opCode.OperandType == operandType)
            {
                yield return BitConverter.ToInt32(il, offset);
                offset += 4;
                continue;
            }

            switch (opCode.OperandType)
            {
                case OperandType.InlineSwitch:
                    offset += 4 + (4 * BitConverter.ToInt32(il, offset));
                    break;
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    offset += 1;
                    break;
                case OperandType.InlineVar:
                    offset += 2;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    offset += 8;
                    break;
                default:
                    offset += 4;
                    break;
            }
        }
    }

    private static OpCode[] OpCodeTable(bool twoByte)
    {
        var table = new OpCode[256];
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var opCode = (OpCode)field.GetValue(null)!;
            if ((opCode.Size == 2) == twoByte)
            {
                table[(ushort)opCode.Value & 0xFF] = opCode;
            }
        }

        return table;
    }

    private static string? GetFeatureName(string? namespaceName)
    {
        if (namespaceName is null ||
            namespaceName.Equals(SharedContractsNamespace, StringComparison.Ordinal) ||
            !namespaceName.StartsWith($"{FeatureNamespace}.", StringComparison.Ordinal))
        {
            return null;
        }

        var remainder = namespaceName[(FeatureNamespace.Length + 1)..];
        var separatorIndex = remainder.IndexOf('.');

        return separatorIndex < 0 ? remainder : remainder[..separatorIndex];
    }

    private static bool IsFeatureContract(string? namespaceName)
    {
        var featureName = GetFeatureName(namespaceName);

        return featureName is not null &&
               IsNamespaceWithin(
                   namespaceName,
                   $"{FeatureNamespace}.{featureName}.Contracts");
    }

    private static bool IsNamespaceWithin(string? namespaceName, string rootNamespace)
    {
        return namespaceName is not null &&
               (namespaceName.Equals(rootNamespace, StringComparison.Ordinal) ||
                namespaceName.StartsWith($"{rootNamespace}.", StringComparison.Ordinal));
    }

    private static string NamespacePattern(string rootNamespace)
    {
        return $"^{Regex.Escape(rootNamespace)}(?:\\..*)?$";
    }

    /// <summary>
    /// Deliberate Catalog and Collection table queries for the Decks SQL rule to find, in
    /// each place a literal compiles to, beside statements the rule allows; never run.
    /// </summary>
    private static class ForeignTableQueryProbe
    {
        public const string Constant = "SELECT p.id FROM public.catalog_prints AS p";

        public static string Initialized { get; } = "UPDATE collection_copies SET quantity = 1";

        public static string Joined() =>
            "SELECT d.id FROM public.decks AS d JOIN \"public\".\"catalog_oracle_cards\" AS c ON c.id = d.id";

        public static string Lowercase() => "delete from public.cards where id = @id";

        public static Func<string> Lambda() => static () => "LOCK TABLE ONLY public.catalog_sets IN SHARE MODE";

        public static async Task<string> Deferred()
        {
            await Task.Yield();
            return "INSERT INTO catalog_imports (id) VALUES (@id)";
        }

        public static string Allowed() =>
            "SELECT e.catalog_print_id FROM public.deck_entries AS e; " +
            "ALTER TABLE ONLY public.deck_entries ADD CONSTRAINT probe_fkey FOREIGN KEY (catalog_print_id) REFERENCES public.catalog_prints(id); " +
            "SELECT relname FROM pg_catalog.pg_class WHERE relname IN ('catalog_prints', 'cards')";
    }

    /// <summary>Deliberate ambient clock reads for the clock rule to find; never called.</summary>
    private static class AmbientClockProbe
    {
        public static DateTime Direct() => DateTime.UtcNow;

        public static Func<DateTimeOffset> Lambda() => static () => DateTimeOffset.Now;

        public static async Task<DateTime> Deferred()
        {
            await Task.Yield();
            return DateTime.Now;
        }

        public static DateTimeOffset Injected(TimeProvider time) => time.GetUtcNow();
    }

    /// <summary>
    /// Deliberate banlist uses for the insert-only rule to find, beside the inserts it allows;
    /// never run.
    /// </summary>
    private static class BanlistUseProbe
    {
        internal sealed class ProbeBanlistRow
        {
            public Guid Id { get; set; }
        }

        internal sealed class ProbeContext(DbContextOptions<ProbeContext> options) : DbContext(options)
        {
            public DbSet<ProbeBanlistRow> Rows => Set<ProbeBanlistRow>();

            protected override void OnModelCreating(ModelBuilder modelBuilder) =>
                modelBuilder.Entity<ProbeBanlistRow>().ToTable("mtg_banlist_entries");
        }

        internal static class InsertingWriter
        {
            public static async Task InsertAsync(ProbeContext context)
            {
                context.Rows.Add(new ProbeBanlistRow { Id = Guid.Empty });
                context.AddRange(new ProbeBanlistRow(), new ProbeBanlistRow());
                var rows = new List<ProbeBanlistRow>();
                foreach (var id in (Guid[])[Guid.Empty])
                {
                    rows.Add(new ProbeBanlistRow { Id = id });
                }

                foreach (var row in rows)
                {
                    context.Rows.Add(row);
                }

                context.Rows.AddRange(rows);
                await context.SaveChangesAsync();
            }

            public static string Grant() => "GRANT INSERT ON TABLE public.mtg_banlist_entries TO \"web\"";
        }

        internal static class QueryingWriter
        {
            public static int Count(ProbeContext context) => context.Rows.Where(static row => row.Id != Guid.Empty).Count();
        }

        internal static class ListingWriter
        {
            public static List<ProbeBanlistRow> List(ProbeContext context) => context.Rows.ToList();

            public static List<ProbeBanlistRow> Copy(ProbeContext context)
            {
                var rows = new List<ProbeBanlistRow>(context.Rows);
                rows.AddRange(context.Rows);
                return rows;
            }
        }

        internal static class DetachedWriter
        {
            public static void Change(ProbeContext context, object row, ReflectionType rowType)
            {
                context.Update(row);
                context.Remove(row);
                _ = context.Find(rowType, Guid.Empty);
            }
        }

        internal sealed class ProbeRowConfiguration : IEntityTypeConfiguration<ProbeBanlistRow>
        {
            public void Configure(EntityTypeBuilder<ProbeBanlistRow> builder) => builder.HasKey(static row => row.Id);
        }

        internal static class MappingNeighbour
        {
            public static bool Any(ProbeContext context) => context.Rows.Where(static row => row.Id != Guid.Empty).Any();
        }

        internal static class FindingWriter
        {
            public static ProbeBanlistRow? Find(ProbeContext context) => context.Rows.Find(Guid.Empty);
        }

        internal static class UpdatingWriter
        {
            public static void Update(ProbeContext context, ProbeBanlistRow row) => context.Rows.Update(row);
        }

        internal static class RemovingWriter
        {
            public static void Remove(ProbeContext context, ProbeBanlistRow row) => context.Remove(row);
        }

        internal static class RawSqlWriter
        {
            public static async Task<string> Deferred()
            {
                await Task.Yield();
                return "SELECT e.id FROM public.mtg_banlist_entries AS e";
            }
        }

        internal static class Viewer
        {
            public static Guid Insert(ProbeContext context)
            {
                var row = new ProbeBanlistRow();
                context.Rows.Add(row);
                return row.Id;
            }
        }
    }
}

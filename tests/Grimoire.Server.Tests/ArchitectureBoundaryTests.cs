using System.Text.RegularExpressions;
using ArchUnitNET.Domain;
using ArchUnitNET.Loader;
using Grimoire.Server.Features.Contracts;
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
            var featureRoot = $"{FeatureNamespace}.{featureName}";
            var implementationPattern = NamespacePattern($"{featureRoot}.Internal");
            var contractPattern = NamespacePattern($"{featureRoot}.Contracts");
            var featurePattern = NamespacePattern(featureRoot);
            var implementation = Types()
                .That()
                .ResideInNamespaceMatching(implementationPattern);
            var externalTypes = Types()
                .That()
                .DoNotResideInNamespaceMatching(featurePattern);
            var contracts = Types()
                .That()
                .ResideInNamespaceMatching(contractPattern);

            var externalBoundaryRule = Types()
                .That()
                .Are(externalTypes)
                .Should()
                .NotDependOnAny(implementation)
                .Because($"{featureName} implementation is internal to that feature");
            var contractPurityRule = Types()
                .That()
                .Are(contracts)
                .Should()
                .NotDependOnAny(implementation)
                .Because($"{featureName} contracts cannot expose internal implementation");

            Assert.True(
                externalBoundaryRule.HasNoViolations(ServerArchitecture),
                $"Code outside {featureName} referenced its internal implementation.");
            Assert.True(
                contractPurityRule.HasNoViolations(ServerArchitecture),
                $"{featureName} contracts referenced internal implementation.");
        }
    }

    [Fact]
    public void InfrastructureDoesNotDependOnFeatureInternals()
    {
        var infrastructure = Types()
            .That()
            .ResideInNamespaceMatching(NamespacePattern(InfrastructureNamespace));
        var allFeatureInternals = Types()
            .That()
            .ResideInNamespaceMatching(
                $"^{Regex.Escape(FeatureNamespace)}\\.[^.]+\\.Internal(?:\\..*)?$");
        var rule = Types()
            .That()
            .Are(infrastructure)
            .Should()
            .NotDependOnAny(allFeatureInternals)
            .Because("infrastructure is an adapter boundary, not a feature implementation");

        Assert.True(
            rule.HasNoViolations(ServerArchitecture),
            "Infrastructure referenced a feature-internal type.");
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
}

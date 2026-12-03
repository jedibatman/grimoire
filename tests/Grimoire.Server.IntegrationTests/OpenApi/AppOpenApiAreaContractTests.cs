using System.Text.Json;
using Grimoire.Server.IntegrationTests.OpenApi.Areas;

namespace Grimoire.Server.IntegrationTests.OpenApi;

/// <summary>
/// Proves that the area contract checks fail, and name the areas involved, for each way the
/// area expectations and the document can disagree. The areas here are synthetic.
/// </summary>
public sealed class AppOpenApiAreaContractTests
{
    /// <summary>
    /// Discovery finds at least today's areas, in ordinal type order. A new area adds its own
    /// file and needs no edit here.
    /// </summary>
    [Fact]
    public void DiscoveryFindsEveryAreaInOrdinalTypeOrder()
    {
        var names = AppOpenApiAreaContract.Discover().Select(static area => area.GetType().Name).ToArray();

        Assert.Equal(names.Order(StringComparer.Ordinal), names);
        Assert.True(names.Length >= AppOpenApiAreaContract.MinimumAreas, $"Discovered {names.Length} areas.");
        Assert.Subset(
            new HashSet<string>(names, StringComparer.Ordinal),
            new HashSet<string>(TodaysAreas, StringComparer.Ordinal));
    }

    [Fact]
    public void FewerAreasThanTheMinimumFail()
    {
        var failures = AppOpenApiAreaContract.PathFailures([Area("one", "/one", ["/one"])], ["/one"]);

        Assert.Contains($"Discovered 1 areas, fewer than the minimum of {AppOpenApiAreaContract.MinimumAreas}.", failures);
    }

    [Fact]
    public void ADocumentPathNoAreaDeclaresFails()
    {
        var failures = AppOpenApiAreaContract.PathFailures(Areas(), [.. DocumentPaths(), "/zeta/9/extra"]);

        Assert.Contains("No area declares the document path /zeta/9/extra.", failures);
    }

    [Fact]
    public void ADeclaredPathTheDocumentLacksFails()
    {
        var failures = AppOpenApiAreaContract.PathFailures(Areas(), [.. DocumentPaths().Where(static path => path != "/alpha/0")]);

        Assert.Contains("FakeArea (alpha) declares /alpha/0, which the document lacks.", failures);
    }

    [Fact]
    public void ADocumentRepeatingAPathFails()
    {
        var failures = AppOpenApiAreaContract.PathFailures(Areas(), [.. DocumentPaths(), "/kappa/9"]);

        Assert.Equal(["The document's paths differ from the declared union: /kappa/9 appears more than once."], failures);
    }

    [Fact]
    public void ADocumentOutOfOrdinalOrderFails()
    {
        var failures = AppOpenApiAreaContract.PathFailures(Areas(), [.. DocumentPaths().Reverse()]);

        Assert.Equal(["The document's paths are not in ordinal order."], failures);
    }

    [Fact]
    public void ADocumentPathMatchingNoAreaFails()
    {
        var failures = AppOpenApiAreaContract.PathFailures(Areas(), [.. DocumentPaths(), "/unowned"]);

        Assert.Contains("The document path /unowned matches no area's prefixes.", failures);
    }

    [Fact]
    public void OverlappingPrefixesFailAndAPathMatchingTwoAreasNamesBoth()
    {
        IAppOpenApiAreaExpectations[] areas = [.. Areas(), Area("nested", "/alpha/0", [])];

        var failures = AppOpenApiAreaContract.PathFailures(areas, DocumentPaths());

        Assert.Contains("FakeArea (alpha) prefix /alpha overlaps FakeArea (nested) prefix /alpha/0.", failures);
        Assert.Contains("The document path /alpha/0 matches the prefixes of FakeArea (alpha) and FakeArea (nested).", failures);
    }

    [Fact]
    public void TwoAreasDeclaringOnePathFailNamingBoth()
    {
        IAppOpenApiAreaExpectations[] areas = [.. Areas(), Area("again", "/again", ["/alpha/0"])];

        var failures = AppOpenApiAreaContract.PathFailures(areas, DocumentPaths());

        Assert.Contains("FakeArea (alpha) and FakeArea (again) both declare /alpha/0.", failures);
    }

    [Fact]
    public void APathOutsideItsAreasPrefixesFails()
    {
        IAppOpenApiAreaExpectations[] areas = [.. Areas().Where(static area => area.Area != "beta"), Area("beta", "/beta", ["/beta/1", "/alphabet"])];

        var failures = AppOpenApiAreaContract.PathFailures(areas, [.. DocumentPaths(), "/alphabet"]);

        Assert.Contains("FakeArea (beta) declares /alphabet, outside its prefixes.", failures);
    }

    [Fact]
    public void MatchingAreasAndDocumentPass()
    {
        Assert.Empty(AppOpenApiAreaContract.PathFailures(Areas(), DocumentPaths()));
        Assert.Empty(AppOpenApiAreaContract.OperationFailures(Areas(), Document("Alpha")));
        Assert.Empty(AppOpenApiAreaContract.ProblemTypeFailures(Areas(), ActualProblemTypes()));
    }

    [Fact]
    public void AWrongTagFails()
    {
        var failures = AppOpenApiAreaContract.OperationFailures(Areas(), Document("Beta"));

        Assert.Equal(["get /alpha/0 carries tags [Beta], but FakeArea (alpha) expects [Alpha]."], failures);
    }

    [Fact]
    public void ABrokenAreaRuleFailsNamingTheArea()
    {
        IAppOpenApiAreaExpectations[] areas = [.. Areas().Where(static area => area.Area != "alpha"), Area("alpha", "/alpha", ["/alpha/0"], rule: "503")];

        var failures = AppOpenApiAreaContract.OperationFailures(areas, Document("Alpha"));

        Assert.Equal(["FakeArea (alpha): get /alpha/0 declares no 503 response."], failures);
    }

    [Fact]
    public void TwoAreasDeclaringOneProblemKeyFailNamingBoth()
    {
        IAppOpenApiAreaExpectations[] areas =
        [
            .. Areas(),
            Area("again", "/again", [], problems: [("get /alpha/0 404", ["urn:grimoire:problem:not-found"])]),
        ];

        var failures = AppOpenApiAreaContract.ProblemTypeFailures(areas, ActualProblemTypes());

        Assert.Contains("FakeArea (alpha) and FakeArea (again) both declare the problem types of get /alpha/0 404.", failures);
    }

    [Fact]
    public void AProblemKeyOneAreaDeclaresTwiceFails()
    {
        IAppOpenApiAreaExpectations[] areas =
        [
            .. Areas().Where(static area => area.Area != "alpha"),
            Area("alpha", "/alpha", ["/alpha/0"], problems: [("get /alpha/0 404", ["urn:grimoire:problem:not-found"]), ("get /alpha/0 404", ["urn:grimoire:problem:other"])]),
        ];

        var failures = AppOpenApiAreaContract.ProblemTypeFailures(areas, ActualProblemTypes());

        Assert.Equal(["FakeArea (alpha) and FakeArea (alpha) both declare the problem types of get /alpha/0 404."], failures);
    }

    [Fact]
    public void ProblemTypesThatDifferFromTheDocumentFail()
    {
        var actual = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["get /alpha/0 404"] = ["urn:grimoire:problem:other"],
            ["get /beta/1 503"] = ["urn:grimoire:problem:unavailable"],
        };

        var failures = AppOpenApiAreaContract.ProblemTypeFailures(Areas(), actual);

        Assert.Equal(
            [
                "No area declares the problem types of get /beta/1 503: [urn:grimoire:problem:unavailable].",
                "get /alpha/0 404 names [urn:grimoire:problem:other], but FakeArea (alpha) expects [urn:grimoire:problem:not-found].",
            ],
            failures);
        Assert.Contains(
            "FakeArea (alpha) declares the problem types of get /alpha/0 404, which the document lacks.",
            AppOpenApiAreaContract.ProblemTypeFailures(Areas(), new Dictionary<string, string[]>(StringComparer.Ordinal)));
    }

    [Fact]
    public void AProblemKeyForAnotherAreasPathFails()
    {
        IAppOpenApiAreaExpectations[] areas =
        [
            .. Areas().Where(static area => area.Area != "beta"),
            Area("beta", "/beta", ["/beta/1"], problems: [("get /alpha/1 404", ["urn:grimoire:problem:not-found"])]),
        ];

        var failures = AppOpenApiAreaContract.ProblemTypeFailures(areas, ActualProblemTypes());

        Assert.Contains("FakeArea (beta) declares the problem types of get /alpha/1 404, which is not one of its paths.", failures);
    }

    private static readonly string[] TodaysAreas =
    [
        "AccountOpenApiExpectations", "AdminOpenApiExpectations", "AnalyticsOpenApiExpectations",
        "CatalogOpenApiExpectations", "CollectionOpenApiExpectations", "DecksOpenApiExpectations",
        "HealthOpenApiExpectations", "PlaytestsOpenApiExpectations", "RulesOpenApiExpectations",
        "SignInOpenApiExpectations",
    ];

    private static readonly string[] OtherAreaNames = ["beta", "gamma", "delta", "epsilon", "zeta", "eta", "theta", "iota", "kappa"];

    /// <summary>Ten areas, <c>alpha</c> to <c>kappa</c>, each owning one path, so the minimum is met.</summary>
    private static IAppOpenApiAreaExpectations[] Areas() =>
    [
        Area("alpha", "/alpha", ["/alpha/0"], problems: [("get /alpha/0 404", ["urn:grimoire:problem:not-found"])]),
        .. OtherAreaNames.Select(static (name, index) => Area(name, $"/{name}", [$"/{name}/{index + 1}"])),
    ];

    private static string[] DocumentPaths() =>
        [.. Areas().SelectMany(static area => area.Paths).Order(StringComparer.Ordinal)];

    private static Dictionary<string, string[]> ActualProblemTypes() =>
        new(StringComparer.Ordinal) { ["get /alpha/0 404"] = ["urn:grimoire:problem:not-found"] };

    /// <summary>A document whose one operation, <c>get /alpha/0</c>, carries <paramref name="tag"/> and answers 200 and 404.</summary>
    private static JsonElement Document(string tag) =>
        JsonElement.Parse("""{"/alpha/0":{"get":{"tags":["TAG"],"responses":{"200":{},"404":{}}}}}""".Replace("TAG", tag, StringComparison.Ordinal));

    private static FakeArea Area(
        string name,
        string prefix,
        string[] paths,
        (string Key, string[] Types)[]? problems = null,
        string? rule = null) =>
        new(name, [prefix], name[..1].ToUpperInvariant() + name[1..], paths, problems ?? [], rule);

    private sealed record FakeArea(
        string Area,
        IReadOnlyList<string> PathPrefixes,
        string Tag,
        IReadOnlyList<string> Paths,
        IReadOnlyList<(string Key, string[] Types)> ProblemTypes,
        string? RequiredStatus) : IAppOpenApiAreaExpectations
    {
        public IEnumerable<string> CheckOperation(string path, string method, JsonElement operation) =>
            RequiredStatus is null ? [] : AppOpenApiAreaRules.Declares(path, method, operation, RequiredStatus);
    }
}

using System.Text.Json;
using Grimoire.GameRules.Glossary;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Glossary;
using Grimoire.Server.IntegrationTests.OpenApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Playtesting.Glossary;

/// <summary>
/// The glossary surface without a database (add-mechanic-glossary tasks 6.3 and 6.4): exactly two
/// session-only <c>GET</c> routes under <c>/app-api</c>, none under <c>/api/v1</c>, nothing in
/// the public document, and wire tokens that agree with the rules library's names.
/// </summary>
public sealed class GlossaryRouteTableTests
{
    [Fact]
    public void MapsTwoSessionOnlyGetRoutesAndNothingUnderTheBearerApi()
    {
        using var factory = GrimoireWebApplicationFactory.Unreachable(null, static builder => builder.UseEnvironment("Development"));
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToArray();

        // The list route is the group prefix with an empty pattern, which the route table keeps with a trailing slash.
        var glossary = endpoints
            .Where(static endpoint => endpoint.RoutePattern.RawText?.Contains("mechanics", StringComparison.OrdinalIgnoreCase) == true)
            .ToArray();
        Assert.Equal(
            [GlossaryEndpoints.Prefix, GlossaryEndpoints.Prefix + "/{id}"],
            glossary.Select(static endpoint => endpoint.RoutePattern.RawText!.TrimEnd('/')).Order(StringComparer.Ordinal));
        Assert.All(glossary, static endpoint =>
        {
            Assert.Equal(["GET"], endpoint.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods);
            Assert.Equal(
                [AccountsPolicies.AuthenticatedUser],
                endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(static data => data.Policy).Where(static policy => policy is not null));
            Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
        });

        Assert.DoesNotContain(endpoints, static endpoint =>
            endpoint.RoutePattern.RawText is { } raw &&
            raw.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) &&
            (raw.Contains("mechanic", StringComparison.OrdinalIgnoreCase) || raw.Contains("glossary", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void ThePublicDocumentHasNoGlossaryOperationOrSchema()
    {
        var text = PublicOpenApiDocument.ReadText();
        Assert.DoesNotContain("mechanics", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Glossary", text, StringComparison.Ordinal);
        Assert.DoesNotContain(GlossaryProblemTypes.MechanicNotFound, text, StringComparison.Ordinal);

        using var app = AppOpenApiDocument.Load();
        var paths = app.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty(GlossaryEndpoints.Prefix, out _));
        Assert.True(paths.TryGetProperty(GlossaryEndpoints.Prefix + "/{id}", out _));
    }

    [Fact]
    public void WireTokensAreTheRulesLibraryNames()
    {
        Assert.All(Enum.GetValues<MechanicKind>(), static value =>
            Assert.Equal(GlossaryNames.NameOf(value), Token(GlossaryRepresentations.Token(value))));
        Assert.All(Enum.GetValues<MechanicEngineStatus>(), static value =>
            Assert.Equal(GlossaryNames.NameOf(value), Token(GlossaryRepresentations.Token(value))));
        Assert.All(Enum.GetValues<MechanicParserRecognition>(), static value =>
            Assert.Equal(GlossaryNames.NameOf(value), Token(GlossaryRepresentations.Token(value))));
        Assert.All(Enum.GetValues<MechanicMatchKind>(), static value =>
            Assert.Equal(GlossaryNames.NameOf(value), Token(GlossaryRepresentations.Token(value))));
        Assert.All(Enum.GetValues<GlossaryRulesState>(), static value =>
            Assert.Equal(GlossaryNames.NameOf(value), Token(GlossaryRepresentations.Token(value))));
    }

    private static string Token<TToken>(TToken token) => JsonSerializer.Deserialize<string>(JsonSerializer.Serialize(token))!;
}

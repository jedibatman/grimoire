using System.Text.Json;
using Grimoire.Server.IntegrationTests.OpenApi;

namespace Grimoire.Server.IntegrationTests.Collection.Portability;

/// <summary>
/// The export-running header in the generated contracts (design, Global Constraints, Export In
/// Progress Notice): the application document declares it on exactly the five browser change
/// success responses, not required, a string enum of <c>true</c>, with the design's
/// description; the public document declares it nowhere.
/// </summary>
public sealed class CollectionExportNoticeOpenApiTests
{
    private const string Header = "X-Grimoire-Collection-Export-Running";

    private const string Description =
        "Present, with the value true, when an export of the signed-in user's collection was running when this change was saved. " +
        "The change is not in that export.";

    [Fact]
    public void TheApplicationDocumentDeclaresTheHeaderOnTheFiveChangeAnswersOnly()
    {
        using var document = AppOpenApiDocument.Load();

        Assert.Equal(
            [
                "delete /app-api/collection/cards/{id} 204",
                "patch /app-api/collection/cards/{id} 200",
                "post /app-api/collection/cards 201",
                "post /app-api/collection/import/{format}/apply 200",
                "post /app-api/collection/undo-add 200"
            ],
            Declarations(document.RootElement).Select(static declaration => declaration.Response).Order(StringComparer.Ordinal));
        Assert.All(Declarations(document.RootElement), static declaration =>
        {
            var header = declaration.Header;
            Assert.False(header.TryGetProperty("required", out var required) && required.GetBoolean(), declaration.Response);
            Assert.Equal(Description, header.GetProperty("description").GetString());
            var schema = header.GetProperty("schema");
            Assert.Equal("string", schema.GetProperty("type").GetString());
            Assert.Equal(["true"], schema.GetProperty("enum").EnumerateArray().Select(static value => value.GetString()));
        });
    }

    [Fact]
    public void ThePublicDocumentDeclaresTheHeaderNowhere()
    {
        using var document = PublicOpenApiDocument.Load();

        Assert.Empty(Declarations(document.RootElement));
        Assert.DoesNotContain(Header, PublicOpenApiDocument.ReadText(), StringComparison.Ordinal);
    }

    /// <summary>Every response that declares the header, as <c>method path status</c> with the header object.</summary>
    private static List<(string Response, JsonElement Header)> Declarations(JsonElement document)
    {
        var found = new List<(string, JsonElement)>();
        foreach (var path in document.GetProperty("paths").EnumerateObject())
        {
            foreach (var operation in path.Value.EnumerateObject())
            {
                if (!operation.Value.TryGetProperty("responses", out var responses))
                {
                    continue;
                }

                foreach (var response in responses.EnumerateObject())
                {
                    if (response.Value.TryGetProperty("headers", out var headers) && headers.TryGetProperty(Header, out var header))
                    {
                        found.Add(($"{operation.Name} {path.Name} {response.Name}", header));
                    }
                }
            }
        }

        return found;
    }
}

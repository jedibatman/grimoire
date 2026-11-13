using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi;

/// <summary>
/// Asserts the checked-in target OpenAPI document. The server build regenerates the
/// document and fails on any byte difference, so these assertions describe the
/// document the running application produces.
/// </summary>
public sealed class TargetOpenApiDocumentTests
{
    private static readonly string[] ExpectedPaths =
    [
        "/app-api/bootstrap/catalog/cards",
        "/app-api/bootstrap/catalog/cards/{id}",
        "/health/live",
        "/health/ready"
    ];

    [Fact]
    public void DocumentIsOpenApi31WithoutServersOrMachineValues()
    {
        using var document = TargetOpenApiDocument.Load();
        var root = document.RootElement;
        var text = TargetOpenApiDocument.ReadText();

        Assert.StartsWith("3.1.", root.GetProperty("openapi").GetString(), StringComparison.Ordinal);
        Assert.False(root.TryGetProperty("servers", out _));
        Assert.Contains("/api/v1", root.GetProperty("info").GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("localhost", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/Users/", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DocumentCoversOnlyTargetOwnedHealthAndBootstrapOperations()
    {
        using var document = TargetOpenApiDocument.Load();
        var paths = document.RootElement
            .GetProperty("paths")
            .EnumerateObject()
            .Select(static path => path.Name)
            .ToArray();

        Assert.Equal(ExpectedPaths, paths);
        Assert.DoesNotContain(paths, static path => path.StartsWith("/api/", StringComparison.Ordinal));
        Assert.DoesNotContain(paths, static path => path.Contains("**", StringComparison.Ordinal));
    }

    [Fact]
    public void BootstrapOperationsAreMarkedAndHealthOperationsAreNot()
    {
        using var document = TargetOpenApiDocument.Load();

        foreach (var path in document.RootElement.GetProperty("paths").EnumerateObject())
        {
            foreach (var operation in path.Value.EnumerateObject())
            {
                var tags = operation.Value
                    .GetProperty("tags")
                    .EnumerateArray()
                    .Select(static tag => tag.GetString()!)
                    .ToArray();
                var isBootstrap = operation.Value.TryGetProperty("x-grimoire-bootstrap", out var marker);

                if (path.Name.StartsWith("/app-api/bootstrap/", StringComparison.Ordinal))
                {
                    Assert.True(isBootstrap, $"{path.Name} lacks the bootstrap marker.");
                    Assert.Equal(JsonValueKind.True, marker.ValueKind);
                    Assert.Equal(["Bootstrap"], tags);
                    Assert.Contains("503", operation.Value.GetProperty("responses").EnumerateObject().Select(static r => r.Name));
                    Assert.Contains("401", operation.Value.GetProperty("responses").EnumerateObject().Select(static r => r.Name));
                }
                else
                {
                    Assert.False(isBootstrap, $"{path.Name} must not carry the bootstrap marker.");
                    Assert.Equal(["Health"], tags);
                }
            }
        }
    }

    [Fact]
    public void CatalogUnavailableProblemDocumentsTheCatalogStates()
    {
        using var document = TargetOpenApiDocument.Load();
        var states = document.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("CatalogUnavailableState")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(static state => state.GetString()!)
            .ToArray();

        Assert.Equal(["absent", "incompatible", "not_ready"], states);
        Assert.Equal(
            "string",
            document.RootElement
                .GetProperty("components")
                .GetProperty("schemas")
                .GetProperty("CatalogUnavailableState")
                .GetProperty("type")
                .GetString());
        Assert.Contains("catalogState", TargetOpenApiDocument.CatalogUnavailableProblemProperties());
        Assert.Contains("traceId", TargetOpenApiDocument.CatalogUnavailableProblemProperties());
    }
}

internal static class TargetOpenApiDocument
{
    private static readonly string DocumentPath = Path.Combine(
        AppContext.BaseDirectory,
        "OpenApi",
        "grimoire-target.json");

    public static string ReadText()
    {
        return File.ReadAllText(DocumentPath);
    }

    public static JsonDocument Load()
    {
        return JsonDocument.Parse(ReadText());
    }

    public static IReadOnlySet<string> CatalogUnavailableProblemProperties()
    {
        return SchemaProperties("CatalogUnavailableProblemDetails").Properties;
    }

    /// <summary>
    /// Asserts that a runtime response body conforms to the schema the document
    /// declares for that operation and status: every required member is present and
    /// no undeclared member appears.
    /// </summary>
    public static void AssertConformsToResponse(
        string documentedPath,
        int status,
        string contentType,
        JsonElement body)
    {
        using var document = Load();
        var reference = document.RootElement
            .GetProperty("paths")
            .GetProperty(documentedPath)
            .GetProperty("get")
            .GetProperty("responses")
            .GetProperty(status.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .GetProperty("content")
            .GetProperty(contentType)
            .GetProperty("schema")
            .GetProperty("$ref")
            .GetString()!;
        var schema = SchemaProperties(reference["#/components/schemas/".Length..]);
        var actual = body
            .EnumerateObject()
            .Select(static property => property.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Subset(schema.Properties.ToHashSet(StringComparer.Ordinal), actual);
        Assert.Superset(schema.Required.ToHashSet(StringComparer.Ordinal), actual);
    }

    private static (IReadOnlySet<string> Properties, IReadOnlySet<string> Required) SchemaProperties(
        string schemaName)
    {
        using var document = Load();
        var schema = document.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty(schemaName);
        var properties = schema
            .GetProperty("properties")
            .EnumerateObject()
            .Select(static property => property.Name)
            .ToHashSet(StringComparer.Ordinal);
        var required = schema.TryGetProperty("required", out var requiredElement)
            ? requiredElement
                .EnumerateArray()
                .Select(static name => name.GetString()!)
                .ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        return (properties, required);
    }
}

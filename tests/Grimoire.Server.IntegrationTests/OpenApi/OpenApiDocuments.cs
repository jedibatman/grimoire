using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Grimoire.Server.IntegrationTests.OpenApi;

/// <summary>The checked-in application document, <c>openapi/grimoire-target.json</c>.</summary>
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
        using var document = Load();
        return OpenApiConformance.SchemaProperties(document.RootElement, "CatalogUnavailableProblemDetails").Properties;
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
        JsonElement body,
        string method = "get")
    {
        using var document = Load();
        OpenApiConformance.AssertTopLevel(document.RootElement, documentedPath, status, contentType, body, method);
    }

    /// <summary>
    /// Asserts the whole body, at every depth, against the declared response schema: see
    /// <see cref="OpenApiConformance.AssertDeep"/>.
    /// </summary>
    public static void AssertConformsDeeply(
        string documentedPath,
        int status,
        string contentType,
        JsonElement body,
        string method = "get")
    {
        using var document = Load();
        OpenApiConformance.AssertDeep(document.RootElement, documentedPath, status, contentType, body, method);
    }
}

/// <summary>
/// The checked-in public document, <c>openapi/grimoire-public.json</c>, read from the
/// repository so the test project needs no link to it.
/// </summary>
internal static class PublicOpenApiDocument
{
    public static string DocumentPath { get; } = FindDocument();

    public static byte[] ReadBytes()
    {
        return File.ReadAllBytes(DocumentPath);
    }

    public static string ReadText()
    {
        return File.ReadAllText(DocumentPath);
    }

    public static JsonDocument Load()
    {
        return JsonDocument.Parse(ReadText());
    }

    public static void AssertConformsDeeply(
        string documentedPath,
        int status,
        string contentType,
        JsonElement body,
        string method = "get")
    {
        using var document = Load();
        OpenApiConformance.AssertDeep(document.RootElement, documentedPath, status, contentType, body, method);
    }

    private static string FindDocument()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent)
        {
            var candidate = Path.Combine(
                directory.FullName, "src", "backend", "Grimoire.Server", "openapi", "grimoire-public.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("openapi/grimoire-public.json was not found above the test output.");
    }
}

/// <summary>Checks runtime JSON against an OpenAPI 3.1 document's declared response schemas.</summary>
internal static class OpenApiConformance
{
    private const string SchemaPrefix = "#/components/schemas/";

    public static JsonElement ResponseSchema(
        JsonElement root,
        string documentedPath,
        int status,
        string contentType,
        string method)
    {
        return root
            .GetProperty("paths")
            .GetProperty(documentedPath)
            .GetProperty(method)
            .GetProperty("responses")
            .GetProperty(status.ToString(CultureInfo.InvariantCulture))
            .GetProperty("content")
            .GetProperty(contentType)
            .GetProperty("schema");
    }

    public static void AssertTopLevel(
        JsonElement root,
        string documentedPath,
        int status,
        string contentType,
        JsonElement body,
        string method)
    {
        var reference = ResponseSchema(root, documentedPath, status, contentType, method)
            .GetProperty("$ref")
            .GetString()!;
        var schema = SchemaProperties(root, reference[SchemaPrefix.Length..]);
        var actual = body
            .EnumerateObject()
            .Select(static property => property.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Subset(schema.Properties.ToHashSet(StringComparer.Ordinal), actual);
        Assert.Superset(schema.Required.ToHashSet(StringComparer.Ordinal), actual);
    }

    /// <summary>
    /// Validates every value against its schema: <c>$ref</c>, <c>anyOf</c>/<c>oneOf</c>
    /// (at least one alternative matches), <c>type</c> including <c>null</c>, <c>enum</c>,
    /// <c>pattern</c>, required members, no undeclared member on an object that declares
    /// properties, <c>additionalProperties</c> maps, and array items.
    /// </summary>
    public static void AssertDeep(
        JsonElement root,
        string documentedPath,
        int status,
        string contentType,
        JsonElement body,
        string method)
    {
        var schema = ResponseSchema(root, documentedPath, status, contentType, method);
        var failure = Validate(root, schema, body, "$");
        Assert.True(failure is null, $"{method.ToUpperInvariant()} {documentedPath} {status}: {failure}");
    }

    public static (IReadOnlySet<string> Properties, IReadOnlySet<string> Required) SchemaProperties(
        JsonElement root,
        string schemaName)
    {
        var schema = root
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

    private static string? Validate(JsonElement root, JsonElement schema, JsonElement value, string location)
    {
        if (schema.TryGetProperty("$ref", out var reference))
        {
            var name = reference.GetString()!;
            Assert.StartsWith(SchemaPrefix, name, StringComparison.Ordinal);
            schema = root.GetProperty("components").GetProperty("schemas").GetProperty(name[SchemaPrefix.Length..]);
        }

        foreach (var combinator in new[] { "anyOf", "oneOf" })
        {
            if (schema.TryGetProperty(combinator, out var alternatives))
            {
                var failures = alternatives.EnumerateArray()
                    .Select(alternative => Validate(root, alternative, value, location))
                    .ToArray();
                if (failures.All(static failure => failure is not null))
                {
                    return $"{location} matches no {combinator} alternative ({string.Join("; ", failures)})";
                }
            }
        }

        if (schema.TryGetProperty("type", out var type) && !MatchesType(type, value))
        {
            return $"{location} is {value.ValueKind}, not {type.GetRawText()}";
        }

        if (schema.TryGetProperty("enum", out var values) &&
            !values.EnumerateArray().Any(allowed => allowed.GetRawText() == value.GetRawText()))
        {
            return $"{location} value {value.GetRawText()} is not in {values.GetRawText()}";
        }

        if (value.ValueKind == JsonValueKind.String &&
            schema.TryGetProperty("pattern", out var pattern) &&
            !Regex.IsMatch(value.GetString()!, pattern.GetString()!, RegexOptions.None, TimeSpan.FromSeconds(1)))
        {
            return $"{location} value {value.GetRawText()} does not match {pattern.GetString()}";
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            return ValidateObject(root, schema, value, location);
        }

        if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out var items))
        {
            var index = 0;
            foreach (var item in value.EnumerateArray())
            {
                if (Validate(root, items, item, $"{location}[{index++}]") is { } failure)
                {
                    return failure;
                }
            }
        }

        return null;
    }

    private static string? ValidateObject(JsonElement root, JsonElement schema, JsonElement value, string location)
    {
        if (schema.TryGetProperty("required", out var required))
        {
            foreach (var name in required.EnumerateArray().Select(static name => name.GetString()!))
            {
                if (!value.TryGetProperty(name, out _))
                {
                    return $"{location} lacks required member {name}";
                }
            }
        }

        var hasProperties = schema.TryGetProperty("properties", out var properties);
        var hasAdditional = schema.TryGetProperty("additionalProperties", out var additional);
        foreach (var member in value.EnumerateObject())
        {
            var memberLocation = $"{location}.{member.Name}";
            if (hasProperties && properties.TryGetProperty(member.Name, out var memberSchema))
            {
                if (Validate(root, memberSchema, member.Value, memberLocation) is { } failure)
                {
                    return failure;
                }
            }
            else if (hasAdditional && additional.ValueKind == JsonValueKind.Object)
            {
                if (Validate(root, additional, member.Value, memberLocation) is { } failure)
                {
                    return failure;
                }
            }
            else if (hasProperties)
            {
                return $"{memberLocation} is not declared";
            }
        }

        return null;
    }

    private static bool MatchesType(JsonElement type, JsonElement value)
    {
        return type.ValueKind == JsonValueKind.Array
            ? type.EnumerateArray().Any(entry => MatchesType(entry.GetString()!, value))
            : MatchesType(type.GetString()!, value);
    }

    private static bool MatchesType(string type, JsonElement value)
    {
        return type switch
        {
            "null" => value.ValueKind == JsonValueKind.Null,
            "string" => value.ValueKind == JsonValueKind.String,
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "object" => value.ValueKind == JsonValueKind.Object,
            "array" => value.ValueKind == JsonValueKind.Array,
            "number" => value.ValueKind == JsonValueKind.Number,
            "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
            _ => throw new InvalidOperationException($"Unknown schema type {type}.")
        };
    }
}

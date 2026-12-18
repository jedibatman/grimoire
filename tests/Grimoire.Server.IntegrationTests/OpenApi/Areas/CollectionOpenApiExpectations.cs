using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi.Areas;

/// <summary>The collection cards, the collection export and import, the owned count lookup, and exact add undo.</summary>
internal sealed class CollectionOpenApiExpectations : IAppOpenApiAreaExpectations
{
    public string Area => "collection";

    public IReadOnlyList<string> PathPrefixes { get; } = ["/app-api/collection"];

    public string Tag => "Collection";

    public IReadOnlyList<string> Paths { get; } =
    [
        "/app-api/collection/cards",
        "/app-api/collection/cards/{id}",
        "/app-api/collection/export/{format}",
        "/app-api/collection/export/{format}/summary",
        "/app-api/collection/import/{format}/apply",
        "/app-api/collection/import/{format}/preview",
        "/app-api/collection/owned-counts",
        "/app-api/collection/undo-add",
    ];

    public IReadOnlyList<(string Key, string[] Types)> ProblemTypes { get; } =
    [
        ("get /app-api/collection/cards 400", ["urn:grimoire:problem:validation"]),
        ("get /app-api/collection/cards 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/collection/cards 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/collection/cards 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/collection/cards 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/collection/cards 404", ["urn:grimoire:problem:collection-card-not-found"]),
        ("post /app-api/collection/cards 409", ["urn:grimoire:problem:collection-conflict", "urn:grimoire:problem:principal-changed"]),
        ("post /app-api/collection/cards 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/collection/cards/{id} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/collection/cards/{id} 404", ["urn:grimoire:problem:collection-card-not-found"]),
        ("get /app-api/collection/cards/{id} 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("patch /app-api/collection/cards/{id} 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("patch /app-api/collection/cards/{id} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("patch /app-api/collection/cards/{id} 404", ["urn:grimoire:problem:collection-card-not-found"]),
        ("patch /app-api/collection/cards/{id} 409", ["urn:grimoire:problem:collection-conflict", "urn:grimoire:problem:principal-changed"]),
        ("patch /app-api/collection/cards/{id} 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("delete /app-api/collection/cards/{id} 400", ["urn:grimoire:problem:antiforgery"]),
        ("delete /app-api/collection/cards/{id} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("delete /app-api/collection/cards/{id} 404", ["urn:grimoire:problem:collection-card-not-found"]),
        ("delete /app-api/collection/cards/{id} 409", ["urn:grimoire:problem:collection-conflict", "urn:grimoire:problem:principal-changed"]),
        ("delete /app-api/collection/cards/{id} 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/collection/export/{format} 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/collection/export/{format} 404", ["https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5"]),
        ("get /app-api/collection/export/{format} 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/collection/export/{format}/summary 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/collection/export/{format}/summary 404", ["https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5"]),
        ("get /app-api/collection/export/{format}/summary 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/collection/import/{format}/preview 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/collection/import/{format}/preview 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/collection/import/{format}/preview 404", ["https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5"]),
        ("post /app-api/collection/import/{format}/preview 409", ["urn:grimoire:problem:principal-changed"]),
        ("post /app-api/collection/import/{format}/preview 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/collection/import/{format}/preview 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/collection/import/{format}/apply 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/collection/import/{format}/apply 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/collection/import/{format}/apply 404", ["https://www.rfc-editor.org/rfc/rfc9110#section-15.5.5"]),
        ("post /app-api/collection/import/{format}/apply 409", ["urn:grimoire:problem:collection-import-stale", "urn:grimoire:problem:collection-conflict", "urn:grimoire:problem:principal-changed"]),
        ("post /app-api/collection/import/{format}/apply 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/collection/import/{format}/apply 422", ["urn:grimoire:problem:collection-import-incomplete"]),
        ("post /app-api/collection/import/{format}/apply 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("get /app-api/collection/owned-counts 400", ["urn:grimoire:problem:validation"]),
        ("get /app-api/collection/owned-counts 401", ["urn:grimoire:problem:unauthenticated"]),
        ("get /app-api/collection/owned-counts 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
        ("post /app-api/collection/undo-add 400", ["urn:grimoire:problem:validation", "urn:grimoire:problem:antiforgery"]),
        ("post /app-api/collection/undo-add 401", ["urn:grimoire:problem:unauthenticated"]),
        ("post /app-api/collection/undo-add 409", ["urn:grimoire:problem:collection-conflict", "urn:grimoire:problem:principal-changed"]),
        ("post /app-api/collection/undo-add 413", ["urn:grimoire:problem:payload-too-large"]),
        ("post /app-api/collection/undo-add 503", ["urn:grimoire:problem:collection-unavailable", "urn:grimoire:problem:identity-unavailable"]),
    ];

    public IEnumerable<string> CheckOperation(string path, string method, JsonElement operation) =>
        [
            .. AppOpenApiAreaRules.SessionOnly(path, method, operation),
            .. AppOpenApiAreaRules.Declares(path, method, operation, "503"),
            .. (path, method) switch
            {
                ("/app-api/collection/cards", "get") =>
                    QueryParameters(path, method, operation, [("sort", false), ("q", false)]).Concat(Answers(path, method, operation, "CollectionBrowserListResponse")),
                ("/app-api/collection/owned-counts", "get") =>
                    QueryParameters(path, method, operation, [("oracle_card_ids", true)]).Concat(Answers(path, method, operation, "CollectionOwnedCountsResponse")),
                ("/app-api/collection/cards", "post") =>
                    Answers(path, method, operation, "CollectionBrowserCreateResponse", "201"),
                ("/app-api/collection/undo-add", "post") =>
                    Takes(path, method, operation, "CollectionUndoAddRequest").Concat(Answers(path, method, operation, "CollectionUndoAddResponse")),
                ("/app-api/collection/export/{format}", "get") =>
                    [
                        .. FormatParameter(path, method, operation, ["manabox-csv", "grimoire-backup"]),
                        .. AnswersFile(path, method, operation, ["text/csv; charset=utf-8", "application/vnd.grimoire.collection-backup+json"])
                    ],
                ("/app-api/collection/export/{format}/summary", "get") =>
                    [
                        .. FormatParameter(path, method, operation, ["manabox-csv", "grimoire-backup"]),
                        .. Answers(path, method, operation, "CollectionExportSummaryResponse")
                    ],
                ("/app-api/collection/import/{format}/preview", "post") =>
                    [
                        .. FormatParameter(path, method, operation, ["manabox-csv", "grimoire-backup"]),
                        .. TakesMultipart(path, method, operation, ["file", "mode"]),
                        .. TakesNoAccountIds(path, method, operation),
                        .. Answers(path, method, operation, "CollectionImportPreviewResponse"),
                        .. BackupSections(path, method)
                    ],
                ("/app-api/collection/import/{format}/apply", "post") =>
                    [
                        .. FormatParameter(path, method, operation, ["manabox-csv", "grimoire-backup"]),
                        .. TakesMultipart(path, method, operation, ["file", "mode", "previewFingerprint"]),
                        .. TakesNoAccountIds(path, method, operation),
                        .. Answers(path, method, operation, "CollectionImportApplyResponse"),
                        .. BackupSections(path, method)
                    ],
                _ => []
            },
        ];

    /// <summary>
    /// The <c>grimoireBackup</c> sections (design, Preview Body): each envelope's member is null or
    /// its section, and each section schema, down to its items, holds exactly the design's
    /// members, every one required.
    /// </summary>
    private static IEnumerable<string> BackupSections(string path, string method)
    {
        using var document = AppOpenApiDocument.Load();
        var root = document.RootElement;
        (string Schema, string Section)[] envelopes =
        [
            ("CollectionImportPreviewResponse", "CollectionBackupPreviewResponse"),
            ("CollectionImportApplyResponse", "CollectionBackupAppliedResponse")
        ];
        foreach (var (schema, section) in envelopes)
        {
            var member = root.GetProperty("components").GetProperty("schemas").GetProperty(schema).GetProperty("properties").GetProperty("grimoireBackup");
            var references = member.TryGetProperty("oneOf", out var oneOf)
                ? oneOf.EnumerateArray().Select(static option => option.TryGetProperty("$ref", out var reference) ? reference.GetString() : option.GetProperty("type").GetString()).ToArray()
                : [];
            if (!references.Order(StringComparer.Ordinal).SequenceEqual([$"#/components/schemas/{section}", "null"]))
            {
                yield return $"{method} {path}: {schema}.grimoireBackup is [{string.Join(", ", references)}], not null or {section}.";
            }
        }

        (string Schema, string[] Members)[] sections =
        [
            ("CollectionBackupPreviewResponse", ["document", "totals", "issueCounts", "issues", "issuesTruncated", "changes", "changesTruncated"]),
            ("CollectionBackupDocumentResponse", ["version", "exportedAt", "source", "account", "copies"]),
            ("CollectionBackupTotalsResponse", ["copiesRead", "copiesToCreate", "copiesToUpdate", "copiesUnchanged", "copiesKeptNewer", "copiesSkipped", "copiesToDelete"]),
            ("CollectionBackupIssueCountResponse", ["severity", "code", "count"]),
            ("CollectionBackupIssueResponse", ["severity", "code", "index", "copyId", "message", "details"]),
            ("CollectionBackupChangeResponse", ["action", "game", "name", "setCode", "collectorNumber", "catalogPrintId", "finish", "condition", "notes", "copies"]),
            ("CollectionBackupAppliedResponse", ["copiesCreated", "copiesUpdated", "copiesDeleted", "copiesUnchanged", "copiesKeptNewer", "copiesSkipped"])
        ];
        foreach (var (schema, members) in sections)
        {
            if (!root.GetProperty("components").GetProperty("schemas").TryGetProperty(schema, out _))
            {
                yield return $"{method} {path}: the document declares no {schema}.";
                continue;
            }

            var (properties, required) = OpenApiConformance.SchemaProperties(root, schema);
            if (!properties.Order(StringComparer.Ordinal).SequenceEqual(members.Order(StringComparer.Ordinal), StringComparer.Ordinal) ||
                !required.Order(StringComparer.Ordinal).SequenceEqual(members.Order(StringComparer.Ordinal), StringComparer.Ordinal))
            {
                yield return $"{method} {path}: {schema} declares [{string.Join(", ", properties)}] with [{string.Join(", ", required)}] required, not [{string.Join(", ", members)}].";
            }
        }

        foreach (var problem in DocumentAccount(root, path, method))
        {
            yield return problem;
        }
    }

    /// <summary>
    /// <c>CollectionBackupDocumentResponse.account</c> (design, Preview Body) is a nullable string
    /// enum of exactly <c>same</c>, <c>none</c>, and <c>other</c>, inline or by reference.
    /// </summary>
    private static IEnumerable<string> DocumentAccount(JsonElement root, string path, string method)
    {
        var schemas = root.GetProperty("components").GetProperty("schemas");
        if (!schemas.TryGetProperty("CollectionBackupDocumentResponse", out var documentSchema) ||
            !documentSchema.GetProperty("properties").TryGetProperty("account", out var account))
        {
            yield break;
        }

        var values = new List<string?>();
        var types = new List<string?>();
        Collect(account);
        var named = values.Where(static value => value is not null).ToArray();
        var nullable = values.Contains(null) || types.Contains("null");
        if (!named.SequenceEqual(["same", "none", "other"]) || !nullable || types.Any(static type => type is not ("string" or "null")))
        {
            yield return $"{method} {path}: CollectionBackupDocumentResponse.account is not a nullable string enum of [same, none, other] (values [{string.Join(", ", values)}], types [{string.Join(", ", types)}]).";
        }

        void Collect(JsonElement schema)
        {
            if (schema.TryGetProperty("$ref", out var reference))
            {
                Collect(schemas.GetProperty(reference.GetString()!["#/components/schemas/".Length..]));
            }

            foreach (var combinator in new[] { "oneOf", "anyOf" })
            {
                if (schema.TryGetProperty(combinator, out var options))
                {
                    foreach (var option in options.EnumerateArray())
                    {
                        Collect(option);
                    }
                }
            }

            if (schema.TryGetProperty("enum", out var enumeration))
            {
                values.AddRange(enumeration.EnumerateArray().Select(static value => value.ValueKind == JsonValueKind.Null ? null : value.GetString()));
            }

            if (schema.TryGetProperty("type", out var type))
            {
                types.AddRange(type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(static item => item.GetString()) : [type.GetString()]);
            }
        }
    }

    /// <summary>The operation's parameters are exactly these string query parameters, in order, each required or not.</summary>
    private static IEnumerable<string> QueryParameters(string path, string method, JsonElement operation, (string Name, bool Required)[] expected)
    {
        var declared = operation.TryGetProperty("parameters", out var parameters)
            ? parameters.EnumerateArray()
                .Select(static parameter => (
                    Name: parameter.GetProperty("name").GetString()!,
                    In: parameter.GetProperty("in").GetString(),
                    Required: parameter.TryGetProperty("required", out var required) && required.GetBoolean(),
                    Type: parameter.GetProperty("schema").GetProperty("type").GetString()))
                .ToArray()
            : [];
        if (!declared.Select(static parameter => (parameter.Name, parameter.Required)).SequenceEqual(expected) ||
            declared.Any(static parameter => parameter is not { In: "query", Type: "string" }))
        {
            yield return $"{method} {path} declares the parameters [{string.Join(", ", declared.Select(static parameter => $"{parameter.In} {parameter.Name} {parameter.Type} required={parameter.Required}"))}].";
        }
    }

    /// <summary>The operation's only parameter is the required <c>format</c> path segment, a string enum of exactly <paramref name="formats"/>.</summary>
    private static IEnumerable<string> FormatParameter(string path, string method, JsonElement operation, string[] formats)
    {
        var parameters = operation.TryGetProperty("parameters", out var declared) ? declared.EnumerateArray().ToArray() : [];
        var schema = parameters.Length == 1 ? parameters[0].GetProperty("schema") : default;
        if (parameters.Length != 1 ||
            parameters[0].GetProperty("name").GetString() != "format" ||
            parameters[0].GetProperty("in").GetString() != "path" ||
            !parameters[0].TryGetProperty("required", out var required) || !required.GetBoolean() ||
            !schema.TryGetProperty("type", out var type) || type.GetString() != "string" ||
            !schema.TryGetProperty("enum", out var values) ||
            !values.EnumerateArray().Select(static value => value.GetString()).SequenceEqual(formats))
        {
            yield return $"{method} {path} does not declare the format path parameter as an enum of [{string.Join(", ", formats)}].";
        }
    }

    /// <summary>
    /// The required request body is <c>multipart/form-data</c> whose required members are exactly
    /// <paramref name="members"/>, and whose properties are those plus the optional
    /// <c>noAccountIds</c> (No-Account Choice).
    /// </summary>
    private static IEnumerable<string> TakesMultipart(string path, string method, JsonElement operation, string[] members)
    {
        var body = operation.GetProperty("requestBody");
        var content = body.GetProperty("content");
        var schema = content.TryGetProperty("multipart/form-data", out var multipart) ? multipart.GetProperty("schema") : default;
        if (!body.TryGetProperty("required", out var required) || !required.GetBoolean() ||
            content.EnumerateObject().Count() != 1 ||
            schema.ValueKind != JsonValueKind.Object ||
            !schema.GetProperty("required").EnumerateArray().Select(static member => member.GetString()).Order(StringComparer.Ordinal)
                .SequenceEqual(members.Order(StringComparer.Ordinal)) ||
            !schema.GetProperty("properties").EnumerateObject().Select(static member => member.Name).Order(StringComparer.Ordinal)
                .SequenceEqual(members.Append("noAccountIds").Order(StringComparer.Ordinal)))
        {
            yield return $"{method} {path} does not take a required multipart body of [{string.Join(", ", members)}] and an optional noAccountIds.";
        }
    }

    /// <summary>
    /// The multipart body's optional <c>noAccountIds</c> is a string <c>enum</c> of <c>use</c>
    /// and <c>new</c>, described as applying only to <c>grimoire-backup</c> (No-Account Choice).
    /// </summary>
    private static IEnumerable<string> TakesNoAccountIds(string path, string method, JsonElement operation)
    {
        var schema = operation.GetProperty("requestBody").GetProperty("content").GetProperty("multipart/form-data").GetProperty("schema");
        if (!schema.GetProperty("properties").TryGetProperty("noAccountIds", out var part) ||
            schema.GetProperty("required").EnumerateArray().Any(static member => member.GetString() == "noAccountIds") ||
            !part.TryGetProperty("type", out var type) || type.GetString() != "string" ||
            !part.TryGetProperty("enum", out var values) ||
            !values.EnumerateArray().Select(static value => value.GetString()).SequenceEqual(["use", "new"]) ||
            !part.TryGetProperty("description", out var description) ||
            !description.GetString()!.Contains("grimoire-backup", StringComparison.Ordinal))
        {
            yield return $"{method} {path} does not declare an optional noAccountIds part of use or new for grimoire-backup only.";
        }
    }

    /// <summary>The success JSON body, <c>200</c> unless <paramref name="status"/> says otherwise, is <paramref name="schema"/>.</summary>
    private static IEnumerable<string> Answers(string path, string method, JsonElement operation, string schema, string status = "200")
    {
        var reference = operation.GetProperty("responses").GetProperty(status).GetProperty("content").GetProperty("application/json")
            .GetProperty("schema").GetProperty("$ref").GetString();
        if (reference != $"#/components/schemas/{schema}")
        {
            yield return $"{method} {path} answers {reference}, not {schema}.";
        }
    }

    /// <summary>The <c>200</c> body is a file in exactly <paramref name="mediaTypes"/>, and nothing else.</summary>
    private static IEnumerable<string> AnswersFile(string path, string method, JsonElement operation, string[] mediaTypes)
    {
        var content = operation.GetProperty("responses").GetProperty("200").TryGetProperty("content", out var declared)
            ? declared.EnumerateObject().Select(static media => media.Name).ToArray()
            : [];
        if (!content.SequenceEqual(mediaTypes))
        {
            yield return $"{method} {path} answers [{string.Join(", ", content)}], not a file in [{string.Join(", ", mediaTypes)}].";
        }
    }

    /// <summary>The required JSON request body is <paramref name="schema"/>.</summary>
    private static IEnumerable<string> Takes(string path, string method, JsonElement operation, string schema)
    {
        var body = operation.GetProperty("requestBody");
        var reference = body.GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString();
        if (reference != $"#/components/schemas/{schema}" || !body.TryGetProperty("required", out var required) || !required.GetBoolean())
        {
            yield return $"{method} {path} takes {reference}, not a required {schema}.";
        }
    }
}

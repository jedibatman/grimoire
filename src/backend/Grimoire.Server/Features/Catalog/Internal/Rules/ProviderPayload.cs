using System.Text.Json;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>
/// A stored provider JSON object read with Elixir <c>Map.get</c> semantics, as Phoenix
/// read the decoded <c>payload</c> map: an absent key is distinct from a JSON
/// <c>null</c>, and only <c>null</c> and <c>false</c> are falsy for <c>||</c>.
/// A value that is not a JSON object reads as the empty map.
/// </summary>
internal readonly struct ProviderPayload
{
    private readonly JsonElement _root;

    public ProviderPayload(JsonElement root)
    {
        _root = root;
    }

    /// <summary>The empty map.</summary>
    public static ProviderPayload Empty => default;

    /// <summary>The underlying element; <c>default</c> for <see cref="Empty"/>.</summary>
    public JsonElement Root => _root;

    public bool IsObject => _root.ValueKind == JsonValueKind.Object;

    /// <summary>Parses stored <c>jsonb</c> text into a self-contained element.</summary>
    public static ProviderPayload Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return new ProviderPayload(ParseElement(json));
    }

    /// <summary>Parses stored <c>jsonb</c> text into a self-contained element.</summary>
    public static JsonElement ParseElement(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary><c>Map.get(payload, key)</c>: the value when the key is present, even a JSON <c>null</c>.</summary>
    public JsonElement? Get(string key)
    {
        return IsObject && _root.TryGetProperty(key, out var value) ? value : null;
    }

    /// <summary>The value when present and neither JSON <c>null</c> nor <c>false</c>.</summary>
    public JsonElement? GetTruthy(string key)
    {
        return Get(key) is { } value && IsTruthy(value) ? value : null;
    }

    /// <summary>The value when it is a JSON string; any other value reads as absent.</summary>
    public string? GetString(string key)
    {
        return Get(key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
    }

    /// <summary>A nested object as a payload; any other value reads as the empty map.</summary>
    public ProviderPayload GetObject(string key)
    {
        return Get(key) is { ValueKind: JsonValueKind.Object } value
            ? new ProviderPayload(value)
            : Empty;
    }

    /// <summary>The value's array items, or none when it is absent or not an array.</summary>
    public IReadOnlyList<JsonElement> GetArray(string key)
    {
        return Get(key) is { ValueKind: JsonValueKind.Array } value
            ? [.. value.EnumerateArray()]
            : [];
    }

    /// <summary>The string items of an array value, in order; other items are skipped.</summary>
    public IReadOnlyList<string> GetStrings(string key)
    {
        return [.. GetArray(key)
            .Where(static item => item.ValueKind == JsonValueKind.String)
            .Select(static item => item.GetString()!)];
    }

    /// <summary>True when the value is JSON <c>true</c>.</summary>
    public bool IsTrue(string key)
    {
        return Get(key) is { ValueKind: JsonValueKind.True };
    }

    /// <summary>Elixir truthiness: everything but <c>nil</c> and <c>false</c>.</summary>
    public static bool IsTruthy(JsonElement value)
    {
        return value.ValueKind is not (JsonValueKind.Null or JsonValueKind.False or JsonValueKind.Undefined);
    }
}

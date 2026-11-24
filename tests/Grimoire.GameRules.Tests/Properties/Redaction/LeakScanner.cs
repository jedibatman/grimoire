using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;

namespace Grimoire.GameRules.Tests.Properties.Redaction;

/// <summary>One hidden identifier found in canonical JSON, with the path where it appears.</summary>
internal sealed record Leak(string Path, string Identifier);

/// <summary>
/// Finds hidden object identifiers in canonical JSON. Every string value and every object key is
/// compared for exact equality, never as a substring, so <c>p1:library:1</c> does not match inside
/// <c>p1:library:12</c> or inside a stack item identifier that embeds it.
/// </summary>
internal static class LeakScanner
{
    public static ImmutableArray<Leak> Scan(string canonicalJson, IReadOnlySet<string> hidden, string root = "$")
    {
        using var document = JsonDocument.Parse(canonicalJson);
        var leaks = ImmutableArray.CreateBuilder<Leak>();
        Visit(document.RootElement, root, hidden, leaks);
        return leaks.ToImmutable();
    }

    private static void Visit(JsonElement element, string path, IReadOnlySet<string> hidden, ImmutableArray<Leak>.Builder leaks)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var child = path + "." + property.Name;
                    if (hidden.Contains(property.Name))
                    {
                        leaks.Add(new Leak(child + " (key)", property.Name));
                    }

                    Visit(property.Value, child, hidden, leaks);
                }

                break;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    Visit(item, path + "[" + index.ToString(CultureInfo.InvariantCulture) + "]", hidden, leaks);
                    index++;
                }

                break;
            case JsonValueKind.String:
                if (element.GetString() is { } value && hidden.Contains(value))
                {
                    leaks.Add(new Leak(path, value));
                }

                break;
            default:
                break;
        }
    }
}

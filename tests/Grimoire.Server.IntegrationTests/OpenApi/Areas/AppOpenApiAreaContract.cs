using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.OpenApi.Areas;

/// <summary>
/// Checks the application OpenAPI document against the discovered areas. Each check answers one
/// message per failure, naming the areas involved, so the tests can prove every failure mode.
/// </summary>
internal static class AppOpenApiAreaContract
{
    /// <summary>The fewest areas discovery may find, so a broken discovery cannot pass empty.</summary>
    public const int MinimumAreas = 10;

    /// <summary>
    /// Every <see cref="IAppOpenApiAreaExpectations"/> class in this assembly's <c>Areas</c>
    /// namespace, in ordinal type-name order. Test doubles elsewhere are not areas.
    /// </summary>
    public static IReadOnlyList<IAppOpenApiAreaExpectations> Discover() =>
    [
        .. typeof(IAppOpenApiAreaExpectations).Assembly.GetTypes()
            .Where(static type =>
                type is { IsClass: true, IsAbstract: false } &&
                type.Namespace == typeof(IAppOpenApiAreaExpectations).Namespace &&
                typeof(IAppOpenApiAreaExpectations).IsAssignableFrom(type))
            .OrderBy(static type => type.FullName, StringComparer.Ordinal)
            .Select(static type => (IAppOpenApiAreaExpectations)Activator.CreateInstance(type, nonPublic: true)!),
    ];

    /// <summary>The areas owning <paramref name="path"/> by prefix.</summary>
    public static IReadOnlyList<IAppOpenApiAreaExpectations> Owners(IReadOnlyList<IAppOpenApiAreaExpectations> areas, string path) =>
        [.. areas.Where(area => area.PathPrefixes.Any(prefix => Under(path, prefix)))];

    /// <summary>
    /// The discovery and path failures: too few areas, overlapping prefixes, a path declared twice
    /// or outside its area's prefixes, a document path owned by no area or by two, and a declared
    /// union that differs, in ordinal order, from the document's paths.
    /// </summary>
    public static IReadOnlyList<string> PathFailures(IReadOnlyList<IAppOpenApiAreaExpectations> areas, IReadOnlyList<string> documentPaths)
    {
        var failures = new List<string>();
        if (areas.Count < MinimumAreas)
        {
            failures.Add($"Discovered {areas.Count} areas, fewer than the minimum of {MinimumAreas}.");
        }

        for (var i = 0; i < areas.Count; i++)
        {
            for (var j = i + 1; j < areas.Count; j++)
            {
                foreach (var left in areas[i].PathPrefixes)
                {
                    foreach (var right in areas[j].PathPrefixes.Where(right => Under(left, right) || Under(right, left)))
                    {
                        failures.Add($"{Name(areas[i])} prefix {left} overlaps {Name(areas[j])} prefix {right}.");
                    }
                }
            }
        }

        var declaredBy = new Dictionary<string, IAppOpenApiAreaExpectations>(StringComparer.Ordinal);
        foreach (var area in areas)
        {
            foreach (var path in area.Paths)
            {
                if (declaredBy.TryGetValue(path, out var other))
                {
                    failures.Add($"{Name(other)} and {Name(area)} both declare {path}.");
                    continue;
                }

                declaredBy[path] = area;
                if (!area.PathPrefixes.Any(prefix => Under(path, prefix)))
                {
                    failures.Add($"{Name(area)} declares {path}, outside its prefixes.");
                }
            }
        }

        foreach (var path in documentPaths)
        {
            var owners = Owners(areas, path);
            if (owners.Count == 0)
            {
                failures.Add($"The document path {path} matches no area's prefixes.");
            }
            else if (owners.Count > 1)
            {
                failures.Add($"The document path {path} matches the prefixes of {string.Join(" and ", owners.Select(Name))}.");
            }
        }

        var declared = declaredBy.Keys.Order(StringComparer.Ordinal).ToArray();
        if (!declared.SequenceEqual(documentPaths, StringComparer.Ordinal))
        {
            var before = failures.Count;
            failures.AddRange(documentPaths.Except(declared, StringComparer.Ordinal).Select(path => $"No area declares the document path {path}."));
            failures.AddRange(declared.Except(documentPaths, StringComparer.Ordinal).Select(path => $"{Name(declaredBy[path])} declares {path}, which the document lacks."));
            if (declared.SequenceEqual(documentPaths.Order(StringComparer.Ordinal), StringComparer.Ordinal))
            {
                failures.Add("The document's paths are not in ordinal order.");
            }
            else if (failures.Count == before)
            {
                var repeated = documentPaths.GroupBy(static path => path, StringComparer.Ordinal).Where(static group => group.Count() > 1).Select(static group => group.Key);
                failures.Add($"The document's paths differ from the declared union: {string.Join(", ", repeated)} appears more than once.");
            }
        }

        return failures;
    }

    /// <summary>The tag and area-rule failures of every operation whose path one area owns.</summary>
    public static IReadOnlyList<string> OperationFailures(IReadOnlyList<IAppOpenApiAreaExpectations> areas, JsonElement paths)
    {
        var failures = new List<string>();
        foreach (var path in paths.EnumerateObject())
        {
            if (Owners(areas, path.Name) is not [var area])
            {
                continue;
            }

            foreach (var operation in path.Value.EnumerateObject())
            {
                var tags = operation.Value.TryGetProperty("tags", out var declared)
                    ? declared.EnumerateArray().Select(static tag => tag.GetString()!).ToArray()
                    : [];
                if (tags is not [var tag] || tag != area.Tag)
                {
                    failures.Add($"{operation.Name} {path.Name} carries tags [{string.Join(", ", tags)}], but {Name(area)} expects [{area.Tag}].");
                }

                failures.AddRange(area.CheckOperation(path.Name, operation.Name, operation.Value).Select(failure => $"{Name(area)}: {failure}"));
            }
        }

        return failures;
    }

    /// <summary>
    /// The problem type failures: a key declared twice or for a path outside its area, and a
    /// declared set of keys or types that differs from the document's.
    /// </summary>
    public static IReadOnlyList<string> ProblemTypeFailures(
        IReadOnlyList<IAppOpenApiAreaExpectations> areas,
        IReadOnlyDictionary<string, string[]> actual)
    {
        var failures = new List<string>();
        var expected = new Dictionary<string, (IAppOpenApiAreaExpectations Area, string[] Types)>(StringComparer.Ordinal);
        foreach (var area in areas)
        {
            foreach (var (key, types) in area.ProblemTypes)
            {
                if (expected.TryGetValue(key, out var other))
                {
                    failures.Add($"{Name(other.Area)} and {Name(area)} both declare the problem types of {key}.");
                    continue;
                }

                expected[key] = (area, types);
                if (key.Split(' ') is not [_, var path, _] || !area.Paths.Contains(path, StringComparer.Ordinal))
                {
                    failures.Add($"{Name(area)} declares the problem types of {key}, which is not one of its paths.");
                }
            }
        }

        foreach (var key in actual.Keys.Except(expected.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            failures.Add($"No area declares the problem types of {key}: [{string.Join(", ", actual[key])}].");
        }

        foreach (var (key, (area, types)) in expected.OrderBy(static entry => entry.Key, StringComparer.Ordinal))
        {
            if (!actual.TryGetValue(key, out var documented))
            {
                failures.Add($"{Name(area)} declares the problem types of {key}, which the document lacks.");
            }
            else if (!types.SequenceEqual(documented, StringComparer.Ordinal))
            {
                failures.Add($"{key} names [{string.Join(", ", documented)}], but {Name(area)} expects [{string.Join(", ", types)}].");
            }
        }

        return failures;
    }

    private static bool Under(string path, string prefix) =>
        string.Equals(path, prefix, StringComparison.Ordinal) || path.StartsWith(prefix + "/", StringComparison.Ordinal);

    private static string Name(IAppOpenApiAreaExpectations area) => $"{area.GetType().Name} ({area.Area})";
}

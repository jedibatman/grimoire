using System.Text.Json;
using Grimoire.Server.Http;

namespace Grimoire.Server.Tests;

/// <summary>
/// Runs the vectors shared with the browser (<c>tests/Fixtures/return-path-vectors.json</c>)
/// against the server rule, so both stacks are held to one file.
/// </summary>
public sealed class TargetReturnPathVectorTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly Lazy<VectorFile> Vectors = new(Load);

    public static TheoryData<string> VectorValues()
    {
        var data = new TheoryData<string>();
        foreach (var vector in Vectors.Value.Vectors)
        {
            data.Add(vector.Value);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(VectorValues))]
    public void ServerRuleMatchesTheSharedVector(string value)
    {
        var vector = Vectors.Value.Vectors.Single(candidate => candidate.Value == value);

        Assert.Equal(vector.Accepted, TargetReturnPaths.IsAcceptable(value));
        Assert.Equal(vector.Accepted ? value : TargetReturnPaths.Default, TargetReturnPaths.Sanitize(value));
        Assert.Equal(vector.LinkTokenPath, TargetReturnPaths.IsLinkTokenPath(PathPart(value)));
    }

    [Fact]
    public void FileConstantsMatchTheServerRule()
    {
        Assert.Equal(TargetReturnPaths.Default, Vectors.Value.Default);
        Assert.Equal(TargetReturnPaths.MaxLength, Vectors.Value.MaxLength);
        Assert.Equal(
            Vectors.Value.Vectors.Count,
            Vectors.Value.Vectors.Select(static vector => vector.Value).Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void FileCoversEveryRuleFamily()
    {
        var vectors = Vectors.Value.Vectors;

        // Every token vector is refused, and the file holds accepted, refused, token,
        // encoded-static-segment, and boundary-length vectors.
        Assert.All(vectors.Where(static vector => vector.LinkTokenPath), static vector => Assert.False(vector.Accepted));
        Assert.Contains(vectors, static vector => vector.Value == "/users/log%2Din/abc123" && vector.LinkTokenPath);
        Assert.Contains(vectors, static vector => vector.Value.Length == TargetReturnPaths.MaxLength && vector.Accepted);
        Assert.Contains(vectors, static vector => vector.Value.Length == TargetReturnPaths.MaxLength + 1 && !vector.Accepted);
        Assert.Contains(vectors, static vector => vector.Value == TargetReturnPaths.AuthorizationContinuePath && vector.Accepted);
    }

    [Fact]
    public void NullIsRefused()
    {
        Assert.False(TargetReturnPaths.IsAcceptable(null));
        Assert.Equal(TargetReturnPaths.Default, TargetReturnPaths.Sanitize(null));
        Assert.False(TargetReturnPaths.IsLinkTokenPath(null));
    }

    private static string PathPart(string value)
    {
        var end = value.IndexOfAny(['?', '#']);
        return end < 0 ? value : value[..end];
    }

    private static VectorFile Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "return-path-vectors.json");
        return JsonSerializer.Deserialize<VectorFile>(
                   File.ReadAllText(path),
                   JsonOptions)
               ?? throw new InvalidOperationException("The return-path vector file is empty.");
    }

    private sealed record VectorFile(string Default, int MaxLength, IReadOnlyList<Vector> Vectors);

    private sealed record Vector(string Value, bool Accepted, bool LinkTokenPath, string Note);
}

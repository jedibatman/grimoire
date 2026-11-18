using System.Net;
using System.Text.Json;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.OpenApi;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// The development bootstrap catalog under <c>/app-api/bootstrap/catalog</c> is retired
/// (design Decision 6): neither OpenAPI document names a bootstrap route, tag,
/// operation, or extension, and every former path, signed in or not, falls to the
/// <c>/app-api</c> boundary fallback without reaching readiness or the read service.
/// </summary>
public sealed class BootstrapRetirementTests
{
    public static TheoryData<string, bool> RetiredRequests()
    {
        var data = new TheoryData<string, bool>();
        foreach (var path in new[]
                 {
                     "/app-api/bootstrap/catalog",
                     "/app-api/bootstrap/catalog/cards",
                     "/app-api/bootstrap/catalog/cards?q=alpha&page=2",
                     "/app-api/bootstrap/catalog/cards/20000000-0000-0000-0000-000000000001"
                 })
        {
            data.Add(path, false);
            data.Add(path, true);
        }

        return data;
    }

    [Fact]
    public void NeitherDocumentNamesABootstrapRouteTagOperationOrExtension()
    {
        foreach (var (name, text) in new[]
                 {
                     ("application", TargetOpenApiDocument.ReadText()),
                     ("public", PublicOpenApiDocument.ReadText())
                 })
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;

            if (root.TryGetProperty("tags", out var tags))
            {
                Assert.DoesNotContain(
                    tags.EnumerateArray().Select(static tag => tag.GetProperty("name").GetString()!),
                    static tag => tag.Contains("bootstrap", StringComparison.OrdinalIgnoreCase));
            }

            foreach (var path in root.GetProperty("paths").EnumerateObject())
            {
                Assert.DoesNotContain("bootstrap", path.Name, StringComparison.OrdinalIgnoreCase);
                foreach (var operation in path.Value.EnumerateObject())
                {
                    var label = $"{name} {operation.Name} {path.Name}";
                    Assert.False(operation.Value.TryGetProperty("x-grimoire-bootstrap", out _), $"{label} carries the bootstrap marker.");
                    if (operation.Value.TryGetProperty("operationId", out var operationId))
                    {
                        Assert.DoesNotContain("bootstrap", operationId.GetString()!, StringComparison.OrdinalIgnoreCase);
                    }

                    if (operation.Value.TryGetProperty("tags", out var operationTags))
                    {
                        Assert.DoesNotContain(
                            operationTags.EnumerateArray().Select(static tag => tag.GetString()!),
                            static tag => tag.Contains("bootstrap", StringComparison.OrdinalIgnoreCase));
                    }
                }
            }

            Assert.DoesNotContain("bootstrap", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [MemberData(nameof(RetiredRequests))]
    public async Task RetiredBootstrapPathIsTheAppApiFallback404(string path, bool signedIn)
    {
        using var logs = new TestLogCollectorProvider();
        using var host = CatalogTransportTestHost.Create(signedIn, logs: logs);
        using var client = host.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(body);
        Assert.Equal(404, problem.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("Target API endpoint not found", problem.RootElement.GetProperty("title").GetString());
        Assert.Equal("urn:grimoire:problem:target-api", problem.RootElement.GetProperty("instance").GetString());
        Assert.DoesNotContain("bootstrap", body, StringComparison.OrdinalIgnoreCase);

        var completion = Assert.Single(logs.Entries, TargetLogEvents.IsRequestCompleted);
        Assert.Equal("/app-api/{**path}", completion.Properties["route"]);
        Assert.Equal(0, host.Readiness.Calls);
        Assert.Equal(0, host.Reads.Calls);
    }
}

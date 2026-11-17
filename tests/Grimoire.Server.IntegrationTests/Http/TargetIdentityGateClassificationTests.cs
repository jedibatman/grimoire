using Grimoire.Server.Http;
using Microsoft.AspNetCore.Http;

namespace Grimoire.Server.IntegrationTests.Http;

/// <summary>Which 503 body each path family gets while the readiness gate is closed.</summary>
public sealed class TargetIdentityGateClassificationTests
{
    [Theory]
    [InlineData("/api/v1", "PublicApi")]
    [InlineData("/api/v1/me", "PublicApi")]
    [InlineData("/API/V1/collections", "PublicApi")]
    [InlineData("/oauth/token", "JsonProtocol")]
    [InlineData("/oauth/token/", "JsonProtocol")]
    [InlineData("/oauth/introspect", "JsonProtocol")]
    [InlineData("/oauth/revoke", "JsonProtocol")]
    [InlineData("/openid/userinfo", "JsonProtocol")]
    [InlineData("/openid/jwks", "JsonProtocol")]
    [InlineData("/.well-known/openid-configuration", "JsonProtocol")]
    [InlineData("/oauth/token/extra", "ProblemDetails")]
    [InlineData("/openid/authorize", "ProblemDetails")]
    [InlineData("/oauth/authorize", "ProblemDetails")]
    [InlineData("/.well-known/other", "ProblemDetails")]
    [InlineData("/auth/callback/google", "ProblemDetails")]
    [InlineData("/", "None")]
    [InlineData("/health/ready", "None")]
    [InlineData("/api/v2/me", "None")]
    [InlineData("/api/health", "None")]
    [InlineData("/api/openapi", "None")]
    [InlineData("/api/unknown", "None")]
    [InlineData("/authors", "None")]
    [InlineData("/assets/app.js", "None")]
    public void PathsClassifyIntoTheirFamily(string path, string expected)
    {
        Assert.Equal(expected, TargetIdentityGate.Classify(new PathString(path), hasGateMetadata: false).ToString());
    }

    [Fact]
    public void GateMetadataClosesAnyOtherEndpoint()
    {
        Assert.Equal(
            "ProblemDetails",
            TargetIdentityGate.Classify(new PathString("/settings/account"), hasGateMetadata: true).ToString());
        Assert.Equal(
            "PublicApi",
            TargetIdentityGate.Classify(new PathString("/api/v1/me"), hasGateMetadata: true).ToString());
    }
}

using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Microsoft.AspNetCore.Http;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// The format card list's parameters (report-engine-coverage design Decision 6): <c>status</c>,
/// then <c>blocker</c>, then <c>page</c>, and the format key itself. No host.
/// </summary>
public sealed class RulesSupportParameterBindingTests
{
    [Theory]
    [InlineData("", "not_supported")]
    [InlineData("?status=", "not_supported")]
    [InlineData("?status=covered", "covered")]
    [InlineData("?status=verified", "verified")]
    [InlineData("?status=not_supported", "not_supported")]
    [InlineData("?status=stale", "stale")]
    [InlineData("?status=not_assessed", "not_assessed")]
    public void AnAbsentOrKnownStatusBinds(string query, string status)
    {
        var request = Bind(query);

        Assert.Equal((status, null, 1), (request.Status, request.Blocker, request.Page));
    }

    [Theory]
    [InlineData("?status=Covered")]
    [InlineData("?status=%20covered")]
    [InlineData("?status=supported")]
    [InlineData("?status=covered&status=covered")]
    [InlineData("?status=&status=")]
    public void AnUnknownOrRepeatedStatusIsRefused(string query)
    {
        AssertRefused(query, "status", CatalogFailureText.InvalidRulesSupportStatus);
    }

    [Theory]
    [InlineData("capability:cap.trample")]
    [InlineData("keyword:devoid")]
    [InlineData("production:prod.example")]
    [InlineData("characteristic:subtype:Vehicle")]
    [InlineData("catalog:missing_type_line")]
    [InlineData("reason:not_lowerable")]
    public void EachKnownKindBindsWithAndWithoutStatus(string blocker)
    {
        var escaped = Uri.EscapeDataString(blocker);

        Assert.Equal(blocker, Bind($"?blocker={escaped}").Blocker);
        Assert.Equal(blocker, Bind($"?status=&blocker={escaped}").Blocker);
        Assert.Equal(blocker, Bind($"?status=not_supported&blocker={escaped}").Blocker);
    }

    [Theory]
    [InlineData("covered")]
    [InlineData("verified")]
    [InlineData("stale")]
    [InlineData("not_assessed")]
    public void ABlockerNeedsTheNotSupportedStatus(string status)
    {
        AssertRefused($"?status={status}&blocker=keyword%3Adevoid", "blocker", CatalogFailureText.RulesSupportBlockerNeedsNotSupported);
    }

    [Theory]
    [InlineData("?blocker=unknown%3Acode")]
    [InlineData("?blocker=Keyword%3Adevoid")]
    [InlineData("?blocker=%20keyword%3Adevoid")]
    [InlineData("?blocker=keyword%3A")]
    [InlineData("?blocker=%3Adevoid")]
    [InlineData("?blocker=keyword")]
    [InlineData("?blocker=keyword%3Adevoid&blocker=keyword%3Adevoid")]
    public void AMalformedOrRepeatedBlockerIsRefused(string query)
    {
        AssertRefused(query, "blocker", CatalogFailureText.InvalidRulesSupportBlocker);
    }

    /// <summary>The cap counts code points, so a key of 200 astral characters binds and one more is refused.</summary>
    [Fact]
    public void TheBlockerIsCappedAtTwoHundredCodePoints()
    {
        const string prefix = "keyword:";
        var astral = char.ConvertFromUtf32(0x1F600);
        var atCap = prefix + string.Concat(Enumerable.Repeat(astral, 200 - prefix.Length));
        var overCap = atCap + "a";

        Assert.Equal(400 - prefix.Length, atCap.Length);
        Assert.Equal(atCap, Bind($"?blocker={Uri.EscapeDataString(atCap)}").Blocker);
        AssertRefused($"?blocker={Uri.EscapeDataString(overCap)}", "blocker", CatalogFailureText.InvalidRulesSupportBlocker);
    }

    [Fact]
    public void AnEmptyBlockerIsNone()
    {
        Assert.Null(Bind("?status=covered&blocker=").Blocker);
    }

    /// <summary>A refused status is reported before a refused blocker.</summary>
    [Fact]
    public void StatusIsCheckedBeforeBlocker()
    {
        AssertRefused("?blocker=nope&status=nope", "status", CatalogFailureText.InvalidRulesSupportStatus);
    }

    [Theory]
    [InlineData("?page=2", 2)]
    [InlineData("?page=0", 1)]
    [InlineData("?page=-1", 1)]
    [InlineData("?page=x", 1)]
    [InlineData("?page=1&page=3", 3)]
    [InlineData("?page=99999999999", 1)]
    public void ThePageBindsAsSearchBindsIt(string query, int page)
    {
        Assert.Equal(page, Bind(query).Page);
        Assert.Equal(CatalogParameterBinder.BindPage(query.Split('=').Last()), Bind(query).Page);
    }

    [Fact]
    public void TheOffsetFollowsThePageSize()
    {
        Assert.Equal(20, RulesSupportCardListRequest.PageSize);
        Assert.Equal(40, new RulesSupportCardListRequest("covered", null, 3).Offset);
    }

    [Theory]
    [InlineData("commander", "commander")]
    [InlineData("vintage", "vintage")]
    [InlineData("Commander", null)]
    [InlineData("edh", null)]
    [InlineData("", null)]
    public void TheFormatKeyIsOneOfTheLegalityKeys(string value, string? key)
    {
        Assert.Equal(key, CatalogParameterBinder.BindFormat(value));
    }

    private static RulesSupportCardListRequest Bind(string query)
    {
        var binding = CatalogParameterBinder.BindRulesSupportCards(new QueryString(query.Length == 0 ? null : query));
        Assert.Null(binding.RefusedKey);
        return Assert.IsType<RulesSupportCardListRequest>(binding.Request);
    }

    private static void AssertRefused(string query, string key, string message)
    {
        var binding = CatalogParameterBinder.BindRulesSupportCards(new QueryString(query));

        Assert.Null(binding.Request);
        Assert.Equal((key, message), (binding.RefusedKey, binding.Message));
    }
}

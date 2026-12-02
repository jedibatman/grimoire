namespace Grimoire.Server.Features.Catalog.Internal.RulesSupport;

/// <summary>The rules support settings under <c>Catalog:RulesSupport</c>.</summary>
internal sealed class RulesSupportOptions
{
    public const string SectionName = "Catalog:RulesSupport";

    /// <summary>
    /// Whether the web host builds the format snapshot in the background once the support
    /// manifest has loaded at startup. On by default; off, the first format read builds it.
    /// </summary>
    public bool BuildAtStartup { get; set; } = true;
}

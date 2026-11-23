using System.Collections.Immutable;

namespace Grimoire.GameRules.Snapshots;

/// <summary>
/// The raw catalog values the snapshot normalizer reads for one oracle card. Every derivation
/// stays in the normalizer. Every member but the identity is optional, and an absent value means
/// the same as <see langword="null"/>.
/// </summary>
/// <remarks>
/// This record is the contract a catalog-side card-facts type mirrors field for field. Changing
/// its members changes that contract.
/// </remarks>
public sealed record CatalogCardFacts
{
    public required string OracleCardId { get; init; }

    public required string Name { get; init; }

    public ImmutableArray<string>? FaceNames { get; init; }

    public string? Layout { get; init; }

    public string? OracleText { get; init; }

    public string? Power { get; init; }

    public string? Toughness { get; init; }

    public string? Loyalty { get; init; }

    public string? Defense { get; init; }

    public ImmutableArray<string>? Keywords { get; init; }

    public ImmutableArray<string>? ColorIdentity { get; init; }

    /// <summary>Format legalities by format key; the normalizer orders keys ordinally.</summary>
    public ImmutableSortedDictionary<string, string>? Legalities { get; init; }

    /// <summary>The catalog mana value; the normalizer truncates it to an integer.</summary>
    public decimal? Cmc { get; init; }

    /// <summary>The single face's name when <see cref="CardFaces"/> is null or empty, and each face's fallback.</summary>
    public string? PayloadName { get; init; }

    /// <summary>The single face's mana cost when <see cref="CardFaces"/> is null or empty, and each face's fallback.</summary>
    public string? PayloadManaCost { get; init; }

    /// <summary>The single face's type line when <see cref="CardFaces"/> is null or empty, and each face's fallback.</summary>
    public string? PayloadTypeLine { get; init; }

    public ImmutableArray<CatalogCardFace>? CardFaces { get; init; }
}

/// <summary>One face of a multi-face catalog card.</summary>
public sealed record CatalogCardFace
{
    public string? Name { get; init; }

    public string? ManaCost { get; init; }

    public string? TypeLine { get; init; }

    public string? OracleText { get; init; }
}

namespace Grimoire.Server.Features.Decks.Internal.Persistence;

// Rows of the deck shape. Every timestamp holds UTC as timestamp(0) without time zone, so a
// writer truncates to whole seconds before it writes; the column would otherwise round.

/// <summary>One row of <c>public.decks</c>.</summary>
internal sealed class DeckRow
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>One of the deck format tokens; <c>commander</c> by default.</summary>
    public string Format { get; set; } = string.Empty;

    public string? Notes { get; set; }

    public Guid UserId { get; set; }

    public DateTime InsertedAt { get; set; }

    /// <summary>Changes only on a metadata update.</summary>
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// One row of <c>public.deck_entries</c>: a quantity of one Oracle card in one section, with
/// or without an exact print. A deck holds at most one no-print entry and one entry per
/// exact print for each section and Oracle card.
/// </summary>
internal sealed class DeckEntryRow
{
    public Guid Id { get; set; }

    /// <summary><c>mainboard</c>, <c>sideboard</c>, or <c>maybeboard</c>.</summary>
    public string Section { get; set; } = string.Empty;

    /// <summary>Always positive.</summary>
    public int Quantity { get; set; }

    public Guid DeckId { get; set; }

    public Guid OracleCardId { get; set; }

    public Guid? CatalogPrintId { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// One row of <c>public.deck_commanders</c>: one designated Oracle card at a position, with a
/// designation identity of its own.
/// </summary>
internal sealed class DeckCommanderRow
{
    public Guid Id { get; set; }

    public Guid CommanderDesignationId { get; set; }

    /// <summary><c>commander</c>, <c>partner</c>, <c>background</c>, or <c>special</c>.</summary>
    public string Role { get; set; } = string.Empty;

    /// <summary>Zero or more, unique within the deck.</summary>
    public int Position { get; set; }

    public Guid DeckId { get; set; }

    public Guid OracleCardId { get; set; }

    public Guid? CatalogPrintId { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>One row of <c>public.mtg_banlist_snapshots</c>. Decks only reads it.</summary>
internal sealed class BanlistSnapshotRow
{
    public Guid Id { get; set; }

    public string Format { get; set; } = string.Empty;

    /// <summary><c>url</c>, <c>file</c>, or <c>manual</c>.</summary>
    public string SourceKind { get; set; } = string.Empty;

    public string SourceUri { get; set; } = string.Empty;

    public string SourceVersion { get; set; } = string.Empty;

    public string SourceSha256 { get; set; } = string.Empty;

    public DateOnly? EffectiveDate { get; set; }

    /// <summary><c>started</c>, <c>completed</c>, or <c>failed</c>.</summary>
    public string Status { get; set; } = string.Empty;

    public int EntryCount { get; set; }

    public int UnresolvedEntryCount { get; set; }

    public string? ErrorSummary { get; set; }

    public DateTime IngestedAt { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>One row of <c>public.mtg_banlist_entries</c>. Decks only reads it.</summary>
internal sealed class BanlistEntryRow
{
    public Guid Id { get; set; }

    public Guid BanlistSnapshotId { get; set; }

    /// <summary>The snapshot's format, repeated on each entry.</summary>
    public string Format { get; set; } = string.Empty;

    public string SourceName { get; set; } = string.Empty;

    public string NormalizedName { get; set; } = string.Empty;

    public string RestrictionKind { get; set; } = string.Empty;

    public string? ConditionText { get; set; }

    public string? Category { get; set; }

    public Guid? OracleCardId { get; set; }

    public string ResolutionStatus { get; set; } = string.Empty;

    public string? ResolutionNotes { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

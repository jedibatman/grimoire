namespace Grimoire.Server.Features.Playtesting.Internal.Persistence;

/// <summary>One row of <c>public.mtg_rulesets</c>: a ruleset's provenance and counts.</summary>
internal sealed class RulesetRow
{
    public Guid Id { get; set; }

    public string RulesVersion { get; set; } = string.Empty;

    public DateOnly? EffectiveDate { get; set; }

    /// <summary><c>url</c> or <c>file</c>.</summary>
    public string SourceKind { get; set; } = string.Empty;

    public string SourceUri { get; set; } = string.Empty;

    public string SourceSha256 { get; set; } = string.Empty;

    public string ParserVersion { get; set; } = string.Empty;

    /// <summary><c>started</c>, <c>completed</c>, or <c>failed</c>.</summary>
    public string Status { get; set; } = string.Empty;

    public int RuleCount { get; set; }

    public int HeadingCount { get; set; }

    public string? ErrorSummary { get; set; }

    public DateTime IngestedAt { get; set; }

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>One row of <c>public.mtg_rule_entries</c>: a rule's structure, never its body.</summary>
internal sealed class RuleEntryRow
{
    public Guid Id { get; set; }

    public Guid RulesetId { get; set; }

    public string Number { get; set; } = string.Empty;

    public string? ParentNumber { get; set; }

    /// <summary>A heading's title; null for a rule.</summary>
    public string? Title { get; set; }

    public int Depth { get; set; }

    public int OrderIndex { get; set; }

    public string EntryDigest { get; set; } = string.Empty;

    public DateTime InsertedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// One row of <c>public.mtg_rule_texts</c>: a stored rule's text and examples, from a source
/// read from a local file. Rows are added once and never changed. The text must never be
/// written to a log, an exception, command output, or a diagnostic event.
/// </summary>
internal sealed class RuleTextRow
{
    public Guid Id { get; set; }

    public Guid RulesetId { get; set; }

    public string Number { get; set; } = string.Empty;

    /// <summary>The numbered line's text, then each continuation line after a line feed.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>The examples as the text of a JSON array of strings, in source order.</summary>
    public string Examples { get; set; } = "[]";

    public DateTime InsertedAt { get; set; }
}

/// <summary>
/// One row of <c>public.mtg_banlist_snapshots</c>, which the deck shape owns. Playtesting only
/// inserts it, with its counts computed before the insert; every read goes through the
/// published Decks reader.
/// </summary>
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

/// <summary>
/// One row of <c>public.mtg_banlist_entries</c>, which the deck shape owns. Playtesting only
/// inserts it.
/// </summary>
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

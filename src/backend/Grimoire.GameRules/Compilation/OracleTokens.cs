using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Compilation;

/// <summary>The closed token classes of normalized Oracle text.</summary>
internal enum OracleTokenClass
{
    /// <summary>Letters of any script, with internal apostrophes or hyphens.</summary>
    Word,

    /// <summary>ASCII digits.</summary>
    Number,

    /// <summary>A power and toughness change or pair, such as <c>+1/+1</c>, <c>-6/-0</c>, or <c>2/2</c>.</summary>
    PtChange,

    /// <summary>One brace group, such as <c>{T}</c> or <c>{W/P}</c>.</summary>
    Symbol,

    /// <summary>One punctuation or symbol character outside a brace group.</summary>
    Punctuation,

    /// <summary>A reference to the card or face by name, in its printed form.</summary>
    Self,

    /// <summary>A possessive ending right after a self reference.</summary>
    Possessive,

    /// <summary>Any other non-control character, one per token.</summary>
    Other,

    /// <summary>The break between two ability lines.</summary>
    LineBreak,
}

/// <summary>
/// One token: its class, its printed text, and its UTF-16 start and end in the face's stored
/// Oracle text.
/// </summary>
internal sealed record OracleToken(OracleTokenClass Class, string Text, int Start, int End) : ICanonicalRecord
{
    /// <summary>The text matching compares.</summary>
    public string Lowered => Text.ToLowerInvariant();

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("class", OracleTokens.NameOf(Class))
        .Field("text", Text)
        .Field("start", Start)
        .Field("end", End)
        .EndObject();
}

/// <summary>One ability line: its tokens and its span in the face's stored text.</summary>
internal sealed record OracleLine(ImmutableArray<OracleToken> Tokens)
{
    public int Start => Tokens[0].Start;

    public int End => Tokens[^1].End;
}

/// <summary>A face's normalized text: its ability lines, or the reason it is malformed.</summary>
internal sealed record NormalizedFace(string Text, ImmutableArray<OracleLine> Lines, string? Failure)
{
    /// <summary>Every token of the face in order, with a line break token between lines.</summary>
    public ImmutableArray<OracleToken> Tokens =>
    [
        .. Lines.SelectMany(static (line, index) => index == 0
            ? line.Tokens
            : line.Tokens.Prepend(new OracleToken(OracleTokenClass.LineBreak, "\n", line.Start, line.Start))),
    ];
}

/// <summary>Token class names and comparisons.</summary>
internal static class OracleTokens
{
    public static string NameOf(OracleTokenClass value) => value switch
    {
        OracleTokenClass.Word => "word",
        OracleTokenClass.Number => "number",
        OracleTokenClass.PtChange => "pt_change",
        OracleTokenClass.Symbol => "symbol",
        OracleTokenClass.Punctuation => "punctuation",
        OracleTokenClass.Self => "self",
        OracleTokenClass.Possessive => "possessive",
        OracleTokenClass.Other => "other",
        OracleTokenClass.LineBreak => "line_break",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    /// <summary>Whether two token sequences agree ordinally on class and printed text.</summary>
    public static bool SameText(ImmutableArray<OracleToken> left, ImmutableArray<OracleToken> right) =>
        left.Length == right.Length &&
        left.Zip(right).All(static pair => pair.First.Class == pair.Second.Class && string.Equals(pair.First.Text, pair.Second.Text, StringComparison.Ordinal));
}

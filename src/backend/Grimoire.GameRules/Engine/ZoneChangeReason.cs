namespace Grimoire.GameRules.Engine;

/// <summary>Why a card object moved from one zone to another, carried by <c>object_zone_changed</c>.</summary>
public enum ZoneChangeReason
{
    /// <summary>A land played from a hand to the battlefield.</summary>
    Played,

    /// <summary>A spell cast from a hand or the command zone to the stack.</summary>
    Cast,

    /// <summary>A resolving spell moving from the stack to the battlefield or a graveyard.</summary>
    Resolved,

    /// <summary>A countered spell moving from the stack to a graveyard.</summary>
    Countered,

    /// <summary>A permanent destroyed by an effect.</summary>
    Destroyed,

    /// <summary>A permanent or a graveyard card exiled by an effect.</summary>
    Exiled,

    /// <summary>A permanent sacrificed to pay a cost.</summary>
    Sacrificed,

    /// <summary>A card discarded from a hand to pay a cost.</summary>
    Discarded,

    /// <summary>A library card put onto the battlefield by a search.</summary>
    Searched,

    /// <summary>A creature with lethal damage put into a graveyard by a state-based action.</summary>
    LethalDamage,

    /// <summary>A creature with toughness 0 or less put into a graveyard by a state-based action.</summary>
    ZeroToughness,

    /// <summary>An attachment put into a graveyard by a state-based action because its host is gone or illegal.</summary>
    InvalidAttachment,

    /// <summary>A dead commander its owner returned from the graveyard to the command zone.</summary>
    ReturnedToCommandZone,

    /// <summary>A legendary permanent its controller did not keep, put into a graveyard by the legend rule.</summary>
    LegendRule,
}

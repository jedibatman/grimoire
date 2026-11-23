using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>Attachments: attaching, detaching, and the invalid-attachment state-based action.</summary>
public sealed partial record GameState
{
    /// <summary>Attaches a modeled battlefield attachment to a legal battlefield host.</summary>
    internal RulesResult<GameState> AttachObject(string playerId, string attachmentId, string hostId) =>
        throw new NotImplementedException();

    /// <summary>Detaches a modeled battlefield attachment.</summary>
    internal RulesResult<GameState> DetachObject(string playerId, string attachmentId) => throw new NotImplementedException();

    /// <summary>
    /// Detaches attachments whose host has left or is no longer legal, moving Auras to the graveyard,
    /// and returns the actions applied as event details.
    /// </summary>
    internal (GameState Game, ImmutableArray<RulesMap> Actions) DetachInvalidAttachments() =>
        throw new NotImplementedException();
}

namespace Grimoire.GameRules.Engine;

/// <summary>Triggered abilities.</summary>
public sealed partial record GameState
{
    /// <summary>Puts the self enters-the-battlefield triggers of an object that just entered on the stack.</summary>
    internal GameState PutEntersBattlefieldTriggersOnStack(GameObject entered) => throw new NotImplementedException();
}

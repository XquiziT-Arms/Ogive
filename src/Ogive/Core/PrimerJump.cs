using Grt.Core;
using Grt.Engine;

namespace Ogive.Core;

/// <summary>GMP's rules for the primer jump (how far the primer alone pushes the bullet), kept in the load the way
/// GMP keeps them so a load unlocked here is unlocked there and the other way round.
/// <list type="bullet">
/// <item>The engine counts the jump for a straight-wall case only (<see cref="CaseShape.IsStraightWall"/>), or for
/// any case once the load says so (gun/gjumpAnyCase).</item>
/// <item>The input is locked behind its warning until the user has read it (gun/gjumpUnlock), unless the load
/// already carries a jump that counts.</item>
/// </list></summary>
public static class PrimerJump
{
    static bool True(string? text) => string.Equals(text?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>The load's case is straight-wall, so the engine counts the jump.</summary>
    public static bool StraightWall(LoadDocument doc) => CaseShape.IsStraightWall(n => doc.GetVar("caliberfile", n));

    /// <summary>The user chose to count the jump for this load although its case is not straight-wall.</summary>
    public static bool AnyCase(LoadDocument doc) => True(doc.Get("gun", "gjumpAnyCase"));

    /// <summary>The engine counts this load's jump.</summary>
    public static bool Counts(LoadDocument doc) => StraightWall(doc) || AnyCase(doc);

    /// <summary>The input cannot be edited yet.</summary>
    public static bool Locked(LoadDocument doc) =>
        !Counts(doc) || (!True(doc.Get("gun", "gjumpUnlock")) && doc.GetNumber("gun", "gjump") == 0);

    /// <summary>Opens the input after the warning was read; for a case that is not straight-wall this is also the
    /// choice to count the jump anyway. One undo step.</summary>
    public static void Unlock(LoadDocument doc)
    {
        using (doc.UndoStep())
        {
            if (!StraightWall(doc) && !AnyCase(doc)) doc.Set("gun", "gjumpAnyCase", "true", type: "boolean");
            if (Locked(doc)) doc.Set("gun", "gjumpUnlock", "true", type: "boolean");
        }
    }
}

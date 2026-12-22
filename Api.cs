using System;
using UnityEngine;

namespace DodgeMod;

/// <summary>
/// For other mods (find it by name: type DodgeMod.Api in the assembly DodgeMod). Enhanced Combat AI learns here what its
/// enemies hear of her rolls.
/// </summary>
public static class Api
{
    private static int _frame = -1;
    private static float _damage;

    /// <summary>
    /// Her body hits the floor in a roll: one on the ground (the dodge key pressed twice), or the one a dolphin dive ends in
    /// (the second argument is true then). After a hard landing it comes later than LandingRoll. Not for side steps.
    /// </summary>
    public static event Action<PlayerMovement, bool> Roll;

    internal static void Floor(PlayerMovement pm, bool fromDive)
    {
        try { Roll?.Invoke(pm, fromDive); }
        catch (Exception e) { Util.Warn("roll", e); }
    }

    internal static void Rolled(float damage)
    {
        _frame = Time.frameCount;
        _damage = damage;
    }

    /// <summary>
    /// True if she has just rolled out of a hard landing in time (in this frame). <paramref name="damage"/> is what the roll
    /// left of the fall's damage: 0 = unhurt, and then the game plays no thud and no cry. The game asks
    /// PlayerMovement.CanTakeFallDamage as she lands and this mod answers in a postfix with Priority.Low: ask in a later one
    /// (Priority.Last).
    /// </summary>
    public static bool LandingRoll(out float damage)
    {
        damage = _damage;
        return _frame == Time.frameCount;
    }
}

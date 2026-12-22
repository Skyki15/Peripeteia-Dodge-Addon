using System;

namespace DodgeMod;

/// <summary>
/// The timed landing roll: the dodge key pressed just before a hard landing takes damage off the fall. Only numbers here,
/// nothing of the game's, so it can be simulated offline.
/// </summary>
internal static class LandingRoll
{
    /// <summary>
    /// The game's own limits (PlayerMovement.Update): a fall hurts from more than this damage on (speed^3 / 700, she falls at
    /// twice Physics.gravity: 10 = about 9 m down), and from more than this many metres.
    /// </summary>
    public const float Hurts = 10f, Height = 3f;

    /// <summary>
    /// Presses this close together (seconds) are one, and the first of them counts: no hammering the key on the way down.
    /// </summary>
    private const float Hammering = 0.5f;

    private static float _pressedAt = -99f, _timedAt = -99f;

    /// <summary>The dodge key was pressed: a dive starts, or she's diving already.</summary>
    public static void Press(float now)
    {
        if (now - _pressedAt > Hammering) _timedAt = now;
        _pressedAt = now;
    }

    /// <summary>Seconds from the press that counts to the landing.</summary>
    public static float Before(float landedAt) => landedAt - _timedAt;

    /// <summary>
    /// What a roll that takes off <paramref name="saves"/> leaves of a fall's damage. The game halves it over her legs in whole
    /// numbers, so less than 2 is nothing.
    /// </summary>
    public static float Left(float damage, float saves)
    {
        float left = damage - Math.Max(0f, saves);
        return left < 2f ? 0f : left;
    }
}

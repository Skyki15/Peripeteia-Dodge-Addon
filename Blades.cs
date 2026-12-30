using System;
using System.Collections.Generic;
using UnityEngine;

namespace DodgeMod;

/// <summary>
/// The blades enemies fight with (1.1.1; the user's wish, 2026-12-27: any melee weapon misses her in a dodge). They aren't the
/// game's meleeWeapon, which was all this mod knew: the bayonet of the Topielec and Iskander's Sword of Stalingrad are guns
/// without bullets whose reload animation is the blow. While it lasts it switches on a trigger box along the blade with a
/// damagearea script, and damagearea.OnTriggerStay hurts her in every physics step for each part of her that is in it.
///
/// A blow that meets her while she's invulnerable is spent as a whole: the box stays on until the animation is over, nearly a
/// second, longer than a side step takes. Fans, trains and other traps use the same script without a gun above them: those
/// still hurt.
/// </summary>
internal static class Blades
{
    private const int PlayerLayer = 8;    // the layer of her body and its hit boxes
    private const float SameBlow = 0.3f;  // blows begin at least 0.8 s apart
    private const float Longest = 1.5f;   // no blow lasts longer than that

    private sealed class Blade
    {
        public damagearea Area;
        public bool Weapon;               // it belongs to a weapon (no: a trap)
        public Animator Anim;             // plays the blow
        public float Dodged = -10f;       // when the blow began that she has dodged
        public float Began, Last = -10f;  // (without an animation) this blow's beginning, the last touch
    }

    private static readonly Dictionary<IntPtr, Blade> Known = new();
    private static float _last = -10f;    // when she last dodged one

    /// <summary>Something that hurts by touch touches <paramref name="other"/>: true if it's a weapon's blow that misses her.</summary>
    public static bool Miss(damagearea area, Collider other)
    {
        bool safe = Dodge.Invulnerable;
        if (!safe && Math.Abs(Time.time - _last) > Longest) return false; // (nearly always)
        if (!Util.Alive(area) || !Util.Alive(other) || other.gameObject.layer != PlayerLayer) return false;
        var blade = Find(area);
        if (!blade.Weapon) return false;
        float began = Began(blade);
        if (Math.Abs(began - blade.Dodged) < SameBlow) return true;
        if (!safe) return false;
        blade.Dodged = began;
        _last = Time.time;
        Dodge.Evaded();
        return true;
    }

    private static Blade Find(damagearea area)
    {
        if (Known.TryGetValue(area.Pointer, out var blade) && Util.Alive(blade.Area)) return blade;
        if (Known.Count >= 100) Known.Clear(); // those of levels long gone
        var gun = area.GetComponentInParent<Shoot>();
        bool weapon = Util.Alive(gun);
        return Known[area.Pointer] = new Blade { Area = area, Weapon = weapon, Anim = weapon ? gun.GetComponent<Animator>() : null };
    }

    /// <summary>When the blow it is in began, from how far its animation has played. (No animation: touches close together are one blow.)</summary>
    private static float Began(Blade blade)
    {
        float now = Time.time;
        if (now - blade.Last > SameBlow) blade.Began = now;
        blade.Last = now;
        if (Util.Alive(blade.Anim))
        {
            var state = blade.Anim.GetCurrentAnimatorStateInfo(0);
            float length = state.length, played = state.normalizedTime;
            if (length > 0.05f) return now - (played - Mathf.Floor(played)) * length;
        }
        return blade.Began;
    }
}

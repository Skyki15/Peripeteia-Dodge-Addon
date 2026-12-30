using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;

namespace DodgeMod;

/// <summary>First-person camera during a dodge.</summary>
public enum FirstPersonCamera { Roll, Tilt, Off }

/// <summary>
/// Dodge: press the dodge key for a quick side step, press it again during the step for a dive roll.
/// </summary>
[BepInPlugin(Guid, Name, Version)]
public class Plugin : BasePlugin
{
    public const string Guid = "community.peripeteia.dodge";
    public const string Name = "Dodge";
    public const string Version = "1.1.1";

    internal static ManualLogSource L;

    internal static ConfigEntry<bool> Enabled, Invulnerable, BodyPose, SoundOn, SidestepSounds, RollSounds, LandSounds, Dive;
    internal static ConfigEntry<KeyCode> Key;
    internal static ConfigEntry<float> StepDistance, StepTime, RollDistance, RollTime, RollWindow, Cooldown, RollIFrames, DiveSpeed, DiveLift, DiveIFrames;
    internal static ConfigEntry<float> LandingRoll, LandingWindow;
    internal static ConfigEntry<float> Lean, DiveHeight, CameraTilt, Volume, SidestepVolume, RollVolume, LandVolume, LandEarlier;
    internal static ConfigEntry<FirstPersonCamera> FirstPerson;

    public override void Load()
    {
        L = Log;

        Enabled = Config.Bind("Dodge", "Enabled", true,
            "Dodge key: a quick side step; pressed again during the step, a dive roll. Jump as she gets up from the roll " +
            "(or just after) to jump straight out of it, keeping its momentum.");
        Key = Config.Bind("Dodge", "Key", KeyCode.V,
            "The dodge key. A/D pick the side (W/S and diagonals work too); with no direction held she dodges to the side she last moved toward. " +
            "(Left Alt is the game's Fluid Lean.)");
        StepDistance = Config.Bind("Dodge", "StepDistance", 4f, "How far a side step goes (metres).");
        StepTime = Config.Bind("Dodge", "StepTime", 0.32f, "How long a side step takes (seconds).");
        RollDistance = Config.Bind("Dodge", "RollDistance", 8f, "How far the dive roll goes (metres).");
        RollTime = Config.Bind("Dodge", "RollTime", 0.8f, "How long the dive roll takes, from the dive until she's back on her feet (seconds).");
        RollWindow = Config.Bind("Dodge", "RollWindow", 0.2f, "A second press up to this many seconds after a side step has ended still rolls.");
        Cooldown = Config.Bind("Dodge", "Cooldown", 0.4f, "Seconds after a dodge before the next one can start.");
        Invulnerable = Config.Bind("Dodge", "Invulnerable", true,
            "Enemy bullets and melee hits don't hurt her during a side step, nor during the first RollIFrames seconds of a roll.");
        RollIFrames = Config.Bind("Dodge", "RollIFrames", 1.5f, new ConfigDescription(
            "How long the dive roll makes her invulnerable, in seconds from the dive (needs Invulnerable on). The roll lasts " +
            "RollTime (0.8 s by default), so anything from that up (1.5) covers the whole roll; 0.62 = until she starts " +
            "getting up, 0 = no invulnerability while rolling.",
            new AcceptableValueRange<float>(0f, 1.5f)));

        Dive = Config.Bind("Dive", "Enabled", true,
            "Dolphin dive: press the dodge key in the air (jumping or falling) and she dives forward head first, arms out, " +
            "and rolls when she hits the ground. The movement keys pick the direction; without them she dives the way " +
            "she's going.");
        DiveSpeed = Config.Bind("Dive", "Speed", 15f, new ConfigDescription(
            "How fast she flies forward in the dive (metres per second); faster if she was already going faster.",
            new AcceptableValueRange<float>(4f, 16f)));
        DiveLift = Config.Bind("Dive", "Lift", 0f, new ConfigDescription(
            "How hard she springs up into the dive (metres per second, fading over a quarter second); 0 = no lift.",
            new AcceptableValueRange<float>(0f, 6f)));
        DiveIFrames = Config.Bind("Dive", "IFrames", 2f, new ConfigDescription(
            "How long the dive makes her invulnerable in the air, in seconds from the dive (needs Invulnerable on). " +
            "The roll she lands in has its own RollIFrames.", new AcceptableValueRange<float>(0f, 2f)));
        LandingRoll = Config.Bind("Dive", "LandingRoll", 20f, new ConfigDescription(
            "Timed landing roll: press the dodge key just before she hits the ground and she rolls out of a hard landing. This is " +
            "how much fall damage that takes off: with 20 she's unhurt from up to about 15 m and half as hurt from 23 m. It also " +
            "makes the landing quieter for enemies (with the mod Enhanced Combat AI). 0 = off.",
            new AcceptableValueRange<float>(0f, 100f)));
        LandingWindow = Config.Bind("Dive", "LandingWindow", 0.3f, new ConfigDescription(
            "How long before the ground the key has to be pressed for the landing roll, in seconds. Pressed earlier it doesn't " +
            "count, and of several quick presses only the first does. If she's diving already, press it again in time.",
            new AcceptableValueRange<float>(0.1f, 1f)));

        BodyPose = Config.Bind("Look", "BodyPose", true,
            "Third person: she leans into the side step, and dives head first into the roll and comes up through a crouch " +
            "(the game has no dodge animations, so the mod poses her body).");
        Lean = Config.Bind("Look", "Lean", 14f, "How far she leans into a side step in third person (degrees).");
        DiveHeight = Config.Bind("Look", "DiveHeight", 0.1f,
            "The dive flies at about her hip height: how much higher her hips go at the top of the leap (metres). " +
            "With empty hands her arms reach forward and catch the floor.");
        FirstPerson = Config.Bind("Look", "FirstPersonCamera", FirstPersonCamera.Roll,
            "First person: Roll = the camera rolls over with her; Tilt = it only tilts and dips; Off = no camera effect.");
        CameraTilt = Config.Bind("Look", "CameraTilt", 5f, "First person: how far the camera leans with a side step (degrees).");

        SoundOn = Config.Bind("Sound", "Enabled", true, "Footstep sounds of the ground at the push-off, when she hits the ground rolling and when she gets up.");
        Volume = Config.Bind("Sound", "Volume", 1f, new ConfigDescription("Loudness of those sounds (1 = like her footsteps).",
            new AcceptableValueRange<float>(0f, 1f)));
        SidestepSounds = Config.Bind("Sound", "SidestepSounds", true,
            "Side steps play one of the mod's built-in side step sounds, picked at random. To use your own, make a " +
            $"{SoundFolder.Sidestep.Folder} folder next to DodgeMod.dll and put WAV files in it. Off: her footsteps.");
        SidestepVolume = Config.Bind("Sound", "SidestepVolume", 1f, new ConfigDescription("Loudness of the side step sounds.",
            new AcceptableValueRange<float>(0f, 1f)));
        RollSounds = Config.Bind("Sound", "RollSounds", true,
            "The dive roll's push-off plays one of the same side step sounds (a different one from the side step's). " +
            "Off: her footsteps.");
        RollVolume = Config.Bind("Sound", "RollVolume", 1f, new ConfigDescription("Loudness of the roll's push-off sound.",
            new AcceptableValueRange<float>(0f, 1f)));
        LandSounds = Config.Bind("Sound", "LandSounds", true,
            "When the roll hits the floor it plays one of the mod's built-in landing sounds, picked at random. To use your " +
            $"own, make a {SoundFolder.RollLand.Folder} folder next to DodgeMod.dll and put WAV files in it. Getting up stays " +
            "her footstep. Off: her footstep.");
        LandVolume = Config.Bind("Sound", "LandVolume", 1f, new ConfigDescription("Loudness of the roll's landing sound.",
            new AcceptableValueRange<float>(0f, 1f)));
        LandEarlier = Config.Bind("Sound", "LandEarlier", 0.2f, new ConfigDescription(
            "How many seconds before her hands touch the floor the landing sound starts, so its impact lines up with the landing.",
            new AcceptableValueRange<float>(0f, 0.35f)));

        Patches.Apply();
        Log.LogInfo($"{Name} {Version} loaded - press {Key.Value} to dodge, again to roll, in the air to dolphin-dive.");
    }
}

/// <summary>
/// Hooks. Which attack is hitting the player? The game damages her through HealthScript.TakeDMG from many places
/// (bullets, explosions, fire, falls...); bullets come from Shoot.shotData and melee hits from meleeWeapon.OnCollisionEnter,
/// so those two set a short-lived context that the damage hooks read. The blades enemies fight with are neither: they hurt
/// through damagearea.OnTriggerStay (Blades). Only those three are dodged.
/// </summary>
internal static class Patches
{
    private static Harmony _harmony;
    private static int _shotDepth, _meleeDepth;

    public static void Apply()
    {
        _harmony = new Harmony(Plugin.Guid);
        bool move = TryPatch(AccessTools.Method(typeof(PlayerMovement), nameof(PlayerMovement.Update)),
            new HarmonyMethod(typeof(Patches), nameof(MovePrefix)), new HarmonyMethod(typeof(Patches), nameof(MovePostfix)));
        bool cam = TryPatch(AccessTools.Method(typeof(CameraPivot), nameof(CameraPivot.Update)),
            new HarmonyMethod(typeof(Patches), nameof(CameraPrefix)));
        // First among the postfixes: other mods that put things in her hands after the animation see the dodge pose.
        bool late = TryPatch(AccessTools.Method(typeof(CameraPivot), nameof(CameraPivot.LateUpdate)), null,
            new HarmonyMethod(typeof(Patches), nameof(LatePostfix)) { priority = Priority.First });

        int damage = 0;
        var damagePrefix = new HarmonyMethod(typeof(Patches), nameof(DamagePrefix));
        foreach (var m in typeof(HealthScript).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            if ((m.Name == "TakeDMG" || m.Name == "TakeDelayedDMG") && TryPatch(m, damagePrefix)) damage++;
        bool limbs = TryPatch(AccessTools.Method(typeof(PlayerHealth), nameof(PlayerHealth.TakeDMG)),
            new HarmonyMethod(typeof(Patches), nameof(LimbPrefix)));
        bool bullets = TryPatch(AccessTools.Method(typeof(Shoot), nameof(Shoot.shotData)),
            new HarmonyMethod(typeof(Patches), nameof(ShotPrefix)), new HarmonyMethod(typeof(Patches), nameof(ShotPostfix)));
        bool melee = TryPatch(AccessTools.Method(typeof(meleeWeapon), nameof(meleeWeapon.OnCollisionEnter)),
            new HarmonyMethod(typeof(Patches), nameof(MeleePrefix)), new HarmonyMethod(typeof(Patches), nameof(MeleePostfix)));
        // First of all: a blow that misses her has nothing to do with the guard of Melee Overhaul.
        bool blades = TryPatch(AccessTools.Method(typeof(damagearea), nameof(damagearea.OnTriggerStay)),
            new HarmonyMethod(typeof(Patches), nameof(BladePrefix)) { priority = Priority.First });

        // A jump pressed during a roll, handed to the game's own jump when she can jump out of it.
        bool jump = TryPatch(AccessTools.Method(typeof(Keybind), nameof(Keybind.justNowDown)),
            new HarmonyMethod(typeof(Patches), nameof(JustNowDownPrefix)));

        // After the mods that rule fall damage out (nothing to roll out of), before Enhanced Combat AI's ears.
        bool fall = TryPatch(AccessTools.Method(typeof(PlayerMovement), nameof(PlayerMovement.CanTakeFallDamage)), null,
            new HarmonyMethod(typeof(Patches), nameof(LandingPostfix)) { priority = Priority.Low });

        var suspend = new HarmonyMethod(typeof(Patches), nameof(BeforeSaveOrLoad));
        int save = 0;
        if (TryPatch(AccessTools.Method(typeof(SaveHandler), nameof(SaveHandler.SaveProcedure)), suspend)) save++;
        if (TryPatch(AccessTools.Method(typeof(SaveHandler), nameof(SaveHandler.LoadProcedure)), suspend)) save++;
        Plugin.L.LogInfo($"Hooks: movement={move} camera={cam} pose={late} damage={damage} limbs={limbs} bullets={bullets} melee={melee} blades={blades} " +
                         $"roll-jump={jump} landing={fall} save/load={save}");
    }

    private static bool TryPatch(MethodBase method, HarmonyMethod prefix, HarmonyMethod postfix = null)
    {
        if (method == null) return false;
        try
        {
            _harmony.Patch(method, prefix, postfix);
            return true;
        }
        catch (Exception e)
        {
            Plugin.L.LogWarning($"Could not hook {method.DeclaringType?.Name}.{method.Name}: {e.Message}");
            return false;
        }
    }

    // ------------------------------------------------------------------ movement and look

    private static void MovePrefix(PlayerMovement __instance)
    {
        _shotDepth = _meleeDepth = 0; // no attack is in progress between frames
        try { Pose.Restore(); } catch (Exception e) { Util.Warn("restore", e); }
        try { Dodge.BeforeMove(__instance); } catch (Exception e) { Util.Warn("dodge-input", e); }
    }

    private static void MovePostfix(PlayerMovement __instance)
    {
        try { Dodge.AfterMove(__instance); } catch (Exception e) { Util.Warn("dodge-move", e); }
    }

    private static void LandingPostfix(PlayerMovement __instance, ref bool __result)
    {
        try { Dodge.Landing(__instance, ref __result); } catch (Exception e) { Util.Warn("landing", e); }
    }

    private static void CameraPrefix()
    {
        try { Pose.Restore(); } catch (Exception e) { Util.Warn("restore", e); }
    }

    private static void LatePostfix(CameraPivot __instance)
    {
        try { Pose.Apply(__instance); } catch (Exception e) { Util.Warn("pose", e); }
    }

    private static bool JustNowDownPrefix(Keybind __instance, ref bool __result)
    {
        try
        {
            if (!Dodge.ForcedJump(__instance)) return true;
            __result = true;
            return false;
        }
        catch { return true; }
    }

    private static void BeforeSaveOrLoad()
    {
        try
        {
            Pose.Restore();
            Dodge.Stop("saving or loading");
        }
        catch (Exception e) { Util.Warn("save-hook", e); }
    }

    // ------------------------------------------------------------------ dodging bullets and melee hits

    private static void ShotPrefix(bool shotbyPlayer)
    {
        if (!shotbyPlayer) _shotDepth++;
    }

    private static void ShotPostfix(bool shotbyPlayer)
    {
        if (!shotbyPlayer && _shotDepth > 0) _shotDepth--;
    }

    private static void MeleePrefix() => _meleeDepth++;

    private static void MeleePostfix()
    {
        if (_meleeDepth > 0) _meleeDepth--;
    }

    /// <summary>A trap, or the edge of a blade an enemy fights with, touches somebody (every physics step).</summary>
    private static bool BladePrefix(damagearea __instance, Collider other)
    {
        try { return !Blades.Miss(__instance, other); }
        catch (Exception e)
        {
            Util.Warn("blades", e);
            return true;
        }
    }

    /// <summary>True if the current bullet or melee hit misses her because she's dodging.</summary>
    private static bool Missed() => (_shotDepth > 0 || _meleeDepth > 0) && Dodge.Invulnerable;

    private static bool DamagePrefix(HealthScript __instance)
    {
        try
        {
            if (!Missed()) return true;
            var pm = Dodge.Player;
            bool player = __instance.isPlayer || (Util.Alive(pm) && Util.Alive(pm.playerHP) && pm.playerHP.Pointer == __instance.Pointer);
            if (!player) return true;
            Dodge.Evaded();
            return false; // skip the damage
        }
        catch (Exception e)
        {
            Util.Warn("damage", e);
            return true;
        }
    }

    private static bool LimbPrefix(ref int __result)
    {
        try
        {
            if (!Missed()) return true;
            __result = 0;
            return false;
        }
        catch (Exception e)
        {
            Util.Warn("limbs", e);
            return true;
        }
    }
}

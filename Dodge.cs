using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace DodgeMod;

/// <summary>
/// The dodge itself. How the game moves her (PlayerMovement.Update): the movement keys make one
/// CharacterController.Move, only while canMove (no PlayerMovement.movementBlockers). A dodge pauses her own walking
/// (our blocker) and moves her after the game's move (the Update postfix):
///  - side step (dodge key): StepDistance in StepTime toward the movement keys held, fast at first, then slowing;
///  - dive roll (dodge key again during the step, or up to RollWindow after it): RollDistance in RollTime the same way,
///    until she's back on her feet.
/// Off an edge (no ground under her for 0.15 s) her own movement takes over, keeping the momentum, and the roll's look
/// finishes quickly in the air. A jump cuts a side step short (keeping its momentum).
/// Jumping out of a roll: once her feet come back under her (JumpFrom into it), or up to JumpGrace after it, the jump
/// key hands her back to the game's own jump (jumpBind.justNowDown && canJump && canMove, with canMove worked out
/// earlier in the same update from the blockers, so letting go in the prefix is enough) and carries the roll on into
/// it. A press earlier in the roll (from its catch on) is remembered: when the moment comes, the game is shown the
/// jump key as pressed for that one frame (Keybind.justNowDown prefix), so its jump runs exactly as if pressed then.
/// While Invulnerable, enemy bullets and melee hits miss her during the step, and during the roll until she gets up.
/// Timed landing roll: the dodge key pressed within LandingWindow before a hard landing (it starts the dolphin dive, or
/// she's diving already) takes LandingRoll off the fall's damage (Landing).
/// </summary>
internal static class Dodge
{
    /// <summary>Dive = the dolphin dive's flight (dodge pressed in the air); on landing it turns into a Roll.</summary>
    public enum Kind { None, Step, Roll, Dive }

    private const float CarryTime = 0.3f, AirLimit = 0.15f, FadeTime = 0.12f, GetUp = 0.78f;
    // Dolphin dive: in the air the body follows her flight, from the roll's own dive (its progress for the tilt):
    // DivePitch degrees (about level) at the top of the arc, DivePitchFollow of the flight path's angle more or less while
    // she rises or comes down (between DivePitchMin and DivePitchMax), eased into over DiveEntry seconds.
    private const float DiveEntry = 0.22f, DiveMinAir = 0.08f, DiveMinHeight = 0.4f, DiveMaxAir = 3f,
                        DiveLiftTime = 0.25f, DiveMaxSpeed = 16f;
    private const float DivePitch = 88f, DivePitchFollow = 0.6f, DivePitchMin = 60f, DivePitchMax = 116f, DiveVySmooth = 0.08f;
    private const float JumpQueueFrom = 0.4f;  // a jump press from here on in a roll is remembered
    private const float JumpFrom = 0.68f;      // ...and goes through from here (her feet under her)
    private const float JumpGrace = 0.2f;      // seconds after a roll a jump still carries it on
    private const float JumpMomentum = 0.6f;   // at least this part of the roll's average speed goes into the jump
    private const float JumpCarry = 0.6f;      // seconds the roll's momentum lasts into the jump (fading)

    private static Kind _kind;
    private static IntPtr _pm;
    private static Vector3 _dir;
    private static float _t, _length, _distance, _speed, _moved;
    private static bool _control;             // we move her (her own walking paused)
    private static float _airTime, _carryLeft, _carrySpeed, _carryTotal = CarryTime;
    private static float _stepDoneAt = -10f;  // a second press shortly after a step still rolls
    private static float _rollDoneAt = -10f;  // a jump shortly after a roll carries it on
    private static bool _jumpQueued, _jumpedOut;
    private static int _forceJumpFrame = -1;  // the frame the game is shown the jump key as pressed
    private static float _cooldownUntil;
    private static float _lastSide = 1f;      // last A/D direction (+1 = right)
    private static float _fadeAt = -1f, _fadeFrom; // a step cut short or turned into a roll: its look fades out
    private static Vector3 _fadeDir;
    private static int _evaded;
    private static bool _hitGround, _gotUp;   // roll sounds played
    private static bool _onFloor;             // other mods know her body has hit the floor in this roll (Api)
    private static float _diveStart, _diveSpeed, _diveLandU, _airSince = -1f, _diveLastY = float.MinValue;
    private static float _diveVy;             // her vertical speed in the dive (m/s, + up), smoothed: the body's tilt follows it
    private static float _speedScale = 1f;    // a roll after a dive starts at the dive's speed
    private static bool _fromDive;            // this roll is a dive's landing
    private static bool _pushed;              // we moved her this frame (KeepFall)
    private static GameObject _blocker;
    private static bool _blocking;
    private static bool _described;
    private static KeyCode _checkedKey = KeyCode.None;

    /// <summary>The player being moved (last seen).</summary>
    public static PlayerMovement Player { get; private set; }

    public static Kind Current => _kind;

    /// <summary>Which way she dodges (level).</summary>
    public static Vector3 Direction => _dir;

    /// <summary>How far into the current step or roll (0..1).</summary>
    public static float Progress => _length > 0f ? Mathf.Clamp01(_t / _length) : 0f;

    /// <summary>The dolphin dive's flight, or the roll it landed in (always head first toward the dive, never backward).</summary>
    public static bool DiveLike => _kind == Kind.Dive || (_kind == Kind.Roll && _fromDive);

    /// <summary>Where the roll a dive landed in started (its progress), for the first-person camera.</summary>
    public static float DiveLandU => _diveLandU;

    /// <summary>Seconds since the dolphin dive started (in the air and in the roll it landed in).</summary>
    public static float DiveTime => DiveLike ? Time.time - _diveStart : 0f;

    /// <summary>How many dodges so far (a new number for each step, roll or dive; a dive's landing keeps its number).</summary>
    public static int Count { get; private set; }

    /// <summary>Bullets and melee hits miss her now.</summary>
    public static bool Invulnerable =>
        Plugin.Invulnerable.Value && _control && (_kind == Kind.Step || (_kind == Kind.Roll && _t < Plugin.RollIFrames.Value) ||
                                                  (_kind == Kind.Dive && Time.time - _diveStart < Plugin.DiveIFrames.Value));

    public static void Evaded() => _evaded++;

    /// <summary>The game's jump key, shown as pressed this frame (a jump remembered from earlier in a roll).</summary>
    public static bool ForcedJump(Keybind k) =>
        _forceJumpFrame >= 0 && _forceJumpFrame == Time.frameCount && Util.Alive(Player) && Player.jumpBind is not null &&
        k.Pointer == Player.jumpBind.Pointer;

    /// <summary>A side step that was cut short or turned into a roll: how much of its look is left, and its direction.</summary>
    public static float StepFade(out Vector3 dir)
    {
        dir = _fadeDir;
        if (_fadeAt < 0f) return 0f;
        float w = _fadeFrom * (1f - (Time.time - _fadeAt) / FadeTime);
        if (w > 0f) return w;
        _fadeAt = -1f;
        return 0f;
    }

    // ------------------------------------------------------------------ PlayerMovement.Update prefix: input

    public static void BeforeMove(PlayerMovement pm)
    {
        if (_forceJumpFrame >= 0 && _forceJumpFrame != Time.frameCount) _forceJumpFrame = -1;
        if (pm.onMainMenu) return;
        Player = pm;
        if (_kind != Kind.None && pm.Pointer != _pm)
        {
            // A different player object (new level): the old one took our blocker with it.
            _kind = Kind.None;
            _control = _blocking = false;
            _carryLeft = 0f;
        }

        bool alive = Util.Alive(pm.playerHP) && !pm.playerHP.dead;
        if (!Plugin.Enabled.Value || !alive || Util.Busy())
        {
            if (_kind != Kind.None || _carryLeft > 0f) End(pm, !alive ? "died" : "paused");
            return;
        }
        CheckKey();
        float side = Axis(pm.horizontalBind);
        if (side != 0f) _lastSide = side;
        // How long she's been off the ground (the game's IsInAir, from its last update).
        if (pm.IsInAir && !pm.LedgeGrab)
        {
            if (_airSince < 0f) _airSince = Time.time;
        }
        else _airSince = -1f;

        if (_kind == Kind.Step && _control && Pressed(pm.jumpBind))
        {
            Cancel(pm, "jumped");
            pm.canMove = true; // this frame, so the game's jump goes through
            return;
        }

        // Jumping out of a roll (a press from its catch on is remembered until her feet are under her).
        if (_kind == Kind.Roll && _control)
        {
            if (Progress >= JumpQueueFrom && Pressed(pm.jumpBind)) _jumpQueued = true;
            if (_jumpQueued && Progress >= JumpFrom)
            {
                JumpOut(pm);
                return;
            }
        }
        else if (_kind == Kind.None && Time.time - _rollDoneAt <= JumpGrace && Pressed(pm.jumpBind) && pm.canJump)
        {
            // Just after a roll: the game jumps by itself; the roll's momentum goes with her.
            _rollDoneAt = -10f;
            Carry(JumpMomentum * Math.Max(0f, Plugin.RollDistance.Value) / Math.Max(0.3f, Plugin.RollTime.Value), JumpCarry);
            Plugin.L.LogInfo($"Dodge: jumped right after the roll, carrying {_carrySpeed:F1} m/s.");
        }

        if (!Input.GetKeyDown(Plugin.Key.Value)) return;
        LandingRoll.Press(Time.time);
        // In the air (jumping, falling, out of a roll she jumped out of): the dolphin dive.
        if ((_kind == Kind.None || !_control) && CanDive(pm))
        {
            StartDive(pm);
            return;
        }
        if (_kind == Kind.Step && _control)
        {
            StartRoll(pm);
            return;
        }
        if (_kind != Kind.None) return;
        if (Time.time - _stepDoneAt <= Math.Max(0f, Plugin.RollWindow.Value) && CanStart(pm))
        {
            StartRoll(pm);
            return;
        }
        if (Time.time < _cooldownUntil || !CanStart(pm)) return;
        StartStep(pm, InputDirection(pm));
    }

    private static bool CanStart(PlayerMovement pm)
    {
        // As the game works out canMove (late in its Update, so canMove itself is a frame behind our own blocker).
        var blockers = pm.movementBlockers;
        if (pm.noMovement || (blockers is not null && blockers.Count > 0)) return false;
        if (pm.LedgeGrab || pm.IsInAir || Time.timeScale <= 0f) return false;
        var cc = pm.attachedCC;
        if (!Util.Alive(cc) || !(cc.isGrounded || pm.IsOnGround)) return false;
        try
        {
            var hub = GameObjects.Instance;
            var inv = Util.Alive(hub) ? hub.inventory3D : null;
            if (Util.Alive(inv) && inv.invOn) return false;
        }
        catch { }
        return true;
    }

    private static void StartStep(PlayerMovement pm, Vector3 dir)
    {
        _kind = Kind.Step;
        _dir = dir;
        _length = Math.Max(0.1f, Plugin.StepTime.Value);
        _distance = Math.Max(0f, Plugin.StepDistance.Value);
        _fadeAt = -1f;
        Begin(pm);
        // The side step has its own sounds (the Sidestep folder) when there are any; the roll keeps her footsteps.
        var own = Plugin.SidestepSounds.Value ? SoundFolder.Sidestep.Pick() : null;
        if (own != null) Thud.Play(pm, Plugin.SidestepVolume.Value, 1f, own);
        else Thud.Play(pm, 0.75f, 1.1f);
    }

    private static void StartRoll(PlayerMovement pm)
    {
        if (_kind == Kind.Step)
        {
            // The step's look hands over to the roll's.
            _fadeFrom = Pose.StepWeight(Progress);
            _fadeAt = Time.time;
            _fadeDir = _dir;
            Report();
        }
        // The roll goes where the movement keys point now (so it can turn the other way after a side step); with no
        // key held, it carries on the way the step went.
        if (HeldDirection(pm, out var held)) _dir = held;
        _kind = Kind.Roll;
        _length = Math.Max(0.3f, Plugin.RollTime.Value);
        _distance = Math.Max(0f, Plugin.RollDistance.Value);
        _hitGround = _gotUp = _onFloor = _jumpQueued = _jumpedOut = false;
        Begin(pm);
        // The dive's push-off gets one of the same sounds as the side step (a different one from the step's); hitting
        // the floor and getting up stay her footsteps.
        var own = Plugin.RollSounds.Value ? SoundFolder.Sidestep.Pick() : null;
        if (own != null) Thud.Play(pm, Plugin.RollVolume.Value, 1f, own);
        else Thud.Play(pm, 0.85f, 1f);
    }

    /// <summary>
    /// Dolphin dive: dodge pressed in the air (off the ground a moment and clear of it, so stairs and bumps don't count),
    /// nothing else holding her, not on a ledge.
    /// </summary>
    private static bool CanDive(PlayerMovement pm)
    {
        if (!Plugin.Dive.Value || Time.time < _cooldownUntil || Time.timeScale <= 0f) return false;
        if (_airSince < 0f || Time.time - _airSince < DiveMinAir || pm.LedgeGrab) return false;
        var blockers = pm.movementBlockers;
        int ours = _blocking ? 1 : 0;
        if (pm.noMovement || (blockers is not null && blockers.Count > ours)) return false;
        var cc = pm.attachedCC;
        if (!Util.Alive(cc) || cc.isGrounded || pm.IsOnGround) return false;
        // Falling fast (these are no stairs) a dive starts at any height, so a hard landing can be rolled out of until the last
        // moment. Half of what hurts: in the last frame before the ground the damage may not be there yet.
        if (pm.possibleDamage < 0.5f * LandingRoll.Hurts && GroundBelow(pm, cc, cc.transform.position) < DiveMinHeight) return false;
        try
        {
            var hub = GameObjects.Instance;
            var inv = Util.Alive(hub) ? hub.inventory3D : null;
            if (Util.Alive(inv) && inv.invOn) return false;
        }
        catch { }
        return true;
    }

    /// <summary>How far below the bottom of her capsule the ground is at <paramref name="at"/> (the capsule's position).</summary>
    private static float GroundBelow(PlayerMovement pm, CharacterController cc, Vector3 at)
    {
        float bottom = cc.center.y - cc.height * 0.5f;
        var from = at + Vector3.up * (bottom + 0.05f);
        int mask = pm.jumpLayers.value != 0 ? pm.jumpLayers.value : Physics.DefaultRaycastLayers;
        float best = 60f;
        var hits = Physics.RaycastAll(from, Vector3.down, 60f, mask, QueryTriggerInteraction.Ignore);
        if (hits != null)
            for (int i = 0; i < hits.Length; i++)
            {
                var h = hits[i];
                // Not her own body (her hitboxes hang below the capsule's bottom).
                if (h.distance < best && Util.Alive(h.collider) && !Util.IsUnder(h.collider.transform, pm.transform)) best = h.distance;
            }
        return Math.Max(0f, best - 0.05f);
    }

    private static void StartDive(PlayerMovement pm)
    {
        if (_kind != Kind.None) Report();
        var cc = pm.attachedCC;
        var v = cc.velocity;
        v.y = 0f;
        // Where to: the movement keys; without them, on the way she's going; standing still, where she looks.
        if (HeldDirection(pm, out var held)) _dir = held;
        else if (v.sqrMagnitude > 2.25f) _dir = v.normalized;
        else _dir = ViewDirection(pm, 0f, 1f);
        _kind = Kind.Dive;
        _length = Math.Max(0.3f, Plugin.RollTime.Value);
        _distance = Math.Max(0f, Plugin.RollDistance.Value);
        _diveSpeed = Math.Min(DiveMaxSpeed, Math.Max(Plugin.DiveSpeed.Value, v.magnitude * 1.1f));
        _hitGround = _gotUp = _onFloor = _jumpQueued = _jumpedOut = false;
        _fadeAt = -1f;
        Begin(pm);
        _diveStart = Time.time;
        _diveLastY = float.MinValue;
        _diveVy = pm.vSpeedVal + Math.Max(0f, Plugin.DiveLift.Value); // the game's own (jump, fall) and the dive's pop
        var own = Plugin.RollSounds.Value ? SoundFolder.Sidestep.Pick() : null;
        if (own != null) Thud.Play(pm, Plugin.RollVolume.Value, 1f, own);
        else Thud.Play(pm, 0.85f, 1f);
        Plugin.L.LogInfo($"Dodge: dolphin dive {Side(_dir)} at {_diveSpeed:F1} m/s, " +
                         $"{GroundBelow(pm, cc, cc.transform.position):F1} m above the ground.");
    }

    /// <summary>
    /// The dive's flight: forward at the dive's speed with a short pop upward, the game's own gravity bringing her
    /// down; the body goes into the dive and holds it. The landing sound starts LandEarlier seconds before she's
    /// expected to hit the ground. On the ground the dive becomes the roll, from the dive frame on, at the dive's speed.
    /// </summary>
    private static void Dive(PlayerMovement pm, CharacterController cc, float dt)
    {
        float since = Time.time - _diveStart;
        // The body follows the flight: leaning back into the leap while she rises, level at the top, head down reaching
        // for the floor as she comes down. That's the roll's own dive, played as far as that tilt, so when she lands
        // the roll carries on from the same frame.
        float path = MathF.Atan2(_diveVy, Math.Max(1f, _diveSpeed)) * Mathf.Rad2Deg;
        float pitch = Math.Clamp(DivePitch - DivePitchFollow * path, DivePitchMin, DivePitchMax);
        float x = Mathf.Clamp01(since / DiveEntry);
        float u = Pose.RollProgressAt(pitch) * (1f - (1f - x) * (1f - x));
        _t = u * _length;
        if (pm.LedgeGrab)
        {
            End(pm, "grabbed a ledge");
            return;
        }
        bool grounded = cc.isGrounded || pm.IsOnGround; // as the game's own move left her
        if (grounded && since > 0.05f)
        {
            Land(pm, u);
            return;
        }
        if (since > DiveMaxAir)
        {
            LetGo(pm, "still falling after the dive");
            return;
        }
        float lift = Math.Max(0f, Plugin.DiveLift.Value) * Math.Max(0f, 1f - since / DiveLiftTime);
        var before = cc.transform.position;
        Push(cc, _dir * (_diveSpeed * dt) + Vector3.up * (lift * dt));
        var after = cc.transform.position;
        var moved = after - before;
        moved.y = 0f;
        _moved += moved.magnitude;
        _speed = _diveSpeed;
        // Falling speed (m/s, + down) from frame to frame: the game's own move (gravity) and ours together.
        bool haveFall = _diveLastY > float.MinValue && dt > 1e-4f;
        float fall = haveFall ? (_diveLastY - after.y) / dt : 0f;
        _diveLastY = after.y;
        if (haveFall) _diveVy += (-fall - _diveVy) * (1f - MathF.Exp(-dt / DiveVySmooth));

        // The landing sound, ahead of the impact: time to fall the height below the spot she'll come down on.
        if (haveFall && !_hitGround && Plugin.LandSounds.Value && SoundFolder.RollLand.HasClips)
        {
            float early = Math.Max(0f, Plugin.LandEarlier.Value);
            float g = 2f * Math.Abs(Physics.gravity.y); // she falls at twice Physics.gravity
            float tHit = FallTime(GroundBelow(pm, cc, after), fall, g);
            tHit = FallTime(GroundBelow(pm, cc, after + _dir * (_diveSpeed * tHit)), fall, g);
            if (tHit <= early)
            {
                _hitGround = true;
                Thud.Play(pm, Plugin.LandVolume.Value, 1f, SoundFolder.RollLand.Pick());
            }
        }
    }

    /// <summary>Seconds to fall <paramref name="h"/> metres starting at <paramref name="v"/> m/s down, with <paramref name="g"/>.</summary>
    private static float FallTime(float h, float v, float g) =>
        h <= 0f ? 0f : (-v + MathF.Sqrt(Math.Max(0f, v * v + 2f * g * h))) / g;

    /// <summary>The dive hits the ground: the roll takes over from the dive frame, starting at the dive's speed.</summary>
    private static void Land(PlayerMovement pm, float u)
    {
        float air = Time.time - _diveStart;
        _kind = Kind.Roll;
        _fromDive = true;
        _diveLandU = Math.Max(u, 0.12f);
        _t = _diveLandU * _length;
        float rollSpeed = _distance / _length * Profile(_diveLandU);
        _speedScale = rollSpeed > 0.1f ? Math.Clamp(_diveSpeed / rollSpeed, 0.3f, 2.5f) : 1f;
        _airTime = 0f;
        if (!_hitGround)
        {
            _hitGround = true;
            var land = Plugin.LandSounds.Value ? SoundFolder.RollLand.Pick() : null;
            if (land != null) Thud.Play(pm, Plugin.LandVolume.Value, 1f, land);
            else Thud.Play(pm, 1f, 0.85f);
        }
        Plugin.L.LogInfo($"Dodge: dolphin dive landed after {air:F2} s and {_moved:F1} m, rolling on at {_diveSpeed:F1} m/s.");
    }

    /// <summary>
    /// PlayerMovement.CanTakeFallDamage postfix. The game asks this in the update after the one she touched the ground in
    /// (IsInAir is worked out after its move) and only then reads possibleDamage for the damage. If she rolls out of the
    /// landing in time, what the roll takes off is gone from it; with nothing left the answer is no: no damage, no thud, no cry.
    /// </summary>
    public static void Landing(PlayerMovement pm, ref bool hurts)
    {
        float saves = Plugin.LandingRoll.Value;
        if (!hurts || saves <= 0f || !DiveLike || !_control || pm.Pointer != _pm) return;
        // The game asks at other times too (falling very fast, and for her implants).
        float damage = pm.possibleDamage;
        if (pm.IsInAir || damage <= LandingRoll.Hurts || pm.verticalDistanceTraveled <= LandingRoll.Height) return;
        float before = LandingRoll.Before(Time.time - Time.deltaTime), window = Plugin.LandingWindow.Value;
        if (before > window)
        {
            Plugin.L.LogInfo($"Dodge: hard landing, pressed too early to roll out of it ({before:F2} s before the ground, " +
                             $"{window:F2} s at most): {damage:F0} damage.");
            return;
        }
        float left = LandingRoll.Left(damage, saves);
        pm.possibleDamage = left;
        hurts = left > 0f;
        Api.Rolled(left);
        Plugin.L.LogInfo($"Dodge: rolled out of a hard landing (pressed {before:F2} s before the ground): {damage:F0} damage down to {left:F0}.");
    }

    private static void Begin(PlayerMovement pm)
    {
        Count++;
        _pm = pm.Pointer;
        _t = _moved = _airTime = _carryLeft = 0f;
        _speedScale = 1f;
        _fromDive = false;
        _evaded = 0;
        _control = true;
        Block(pm, true);
        pm.canMove = false; // this frame too: no walking
        if (_described) return;
        _described = true;
        Pose.Describe(pm);
    }

    // ------------------------------------------------------------------ PlayerMovement.Update postfix: movement

    public static void AfterMove(PlayerMovement pm)
    {
        if (pm.onMainMenu || (_pm != IntPtr.Zero && pm.Pointer != _pm)) return;
        var cc = pm.attachedCC;
        if (!Util.Alive(cc))
        {
            if (_kind != Kind.None) End(pm, "no controller");
            return;
        }
        // Her vertical speed from the game's own move this frame (gravity, a jump), before our Move replaces it.
        float gameVy = cc.velocity.y;
        _pushed = false;
        Move(pm, cc, Time.deltaTime);
        if (_pushed) KeepFall(pm, gameVy);
    }

    private static void Move(PlayerMovement pm, CharacterController cc, float dt)
    {
        if (_carryLeft > 0f)
        {
            // Momentum after her own movement has taken over again (jumped, off an edge).
            _carryLeft -= dt;
            if (_carryLeft > 0f) Push(cc, _dir * (_carrySpeed * (_carryLeft / _carryTotal) * dt));
        }
        if (_kind == Kind.None) return;
        if (_kind == Kind.Dive)
        {
            if (_control) Dive(pm, cc, dt);
            else Finish(pm);
            return;
        }

        // In the air (jumped out, off an edge) the roll's look finishes quickly: she springs up out of the crouch.
        _t += _control ? dt : dt * (_jumpedOut ? 2.5f : 2f);
        float u = Progress;
        if (_control)
        {
            _speed = _distance / _length * Profile(u) * _speedScale;
            bool grounded = cc.isGrounded || pm.IsOnGround; // as the game's own move left her
            var before = cc.transform.position;
            Push(cc, _dir * (_speed * dt) + Vector3.down * (2f * dt));
            var moved = cc.transform.position - before;
            moved.y = 0f;
            _moved += moved.magnitude;
            _airTime = grounded ? 0f : _airTime + dt;
            if (_airTime > AirLimit) LetGo(pm, "left the ground");
        }

        if (_kind == Kind.Roll)
        {
            // Hitting the floor (hands down at 44% of the roll): one of the RollLand sounds (a body landing) when there are
            // any, started LandEarlier seconds before so its impact lines up; else her footstep, right on the touch.
            bool own = Plugin.LandSounds.Value && SoundFolder.RollLand.HasClips;
            float floorAt = 0.44f * _length, landAt = floorAt - (own ? Math.Max(0f, Plugin.LandEarlier.Value) : 0f);
            if (!_hitGround && _t >= landAt)
            {
                _hitGround = true;
                var land = own ? SoundFolder.RollLand.Pick() : null;
                if (land != null) Thud.Play(pm, Plugin.LandVolume.Value, 1f, land);
                else Thud.Play(pm, 1f, 0.85f);
            }
            if (!_onFloor && _control && _airTime <= 0f && _t >= floorAt)
            {
                _onFloor = true;
                Api.Floor(pm, _fromDive);
            }
            if (!_gotUp && u >= 0.8f)
            {
                _gotUp = true;
                Thud.Play(pm, 0.7f, 1.05f);
            }
        }
        if (_t >= _length) Finish(pm);
    }

    private static void Push(CharacterController cc, Vector3 delta)
    {
        cc.Move(delta);
        _pushed = true;
    }

    /// <summary>
    /// After our own Move. At the start of its update the game reads CharacterController.velocity, which is the LAST
    /// Move's (ours now), to see whether she's still going up or down: in the air it keeps the fastest fall
    /// (attachedCCvelocity, which also sets her fall damage), and when that's under a frame's worth it zeroes its fall
    /// speed (vSpeedVal), as for hitting a ceiling. Our level Move hid her fall from it, so it zeroed the fall every
    /// frame and she glided (the dive, and the momentum carried out of a jump). So it's shown its own move's vertical
    /// speed instead: the fastest fall takes it in, and the zeroing is skipped (useSavedVerticalVelocity, the game's own
    /// "keep the fall speed" count) while its own move really was taking her up or down.
    /// </summary>
    private static void KeepFall(PlayerMovement pm, float gameVy)
    {
        if (!pm.IsInAir || pm.LedgeGrab) return; // on the ground or hanging on a ledge it resets these itself
        if (gameVy < pm.attachedCCvelocity) pm.attachedCCvelocity = gameVy;
        // What it would have read without our Move: in a jump the speed itself, after it the fastest fall.
        float seen = pm.IsJumping ? gameVy : pm.attachedCCvelocity;
        if (Math.Abs(seen) >= Time.deltaTime && pm.useSavedVerticalVelocity < 1) pm.useSavedVerticalVelocity = 1;
    }

    /// <summary>Speed through a move, compared to its average: fast at the push-off, slowing down.</summary>
    private static float Profile(float u) =>
        _kind == Kind.Step ? 1.5f * MathF.Sqrt(1f - u) : 1.6f * MathF.Pow(1f - u, 0.6f);

    // ------------------------------------------------------------------ ending

    private static void Finish(PlayerMovement pm)
    {
        Report();
        if (_kind == Kind.Step)
        {
            _stepDoneAt = Time.time;
            _cooldownUntil = Time.time + Math.Max(Plugin.RollWindow.Value, Plugin.Cooldown.Value);
        }
        else
        {
            _stepDoneAt = -10f;
            _rollDoneAt = _control ? Time.time : -10f; // still on her feet: a jump right after carries the roll on
            _cooldownUntil = Time.time + Math.Max(0f, Plugin.Cooldown.Value);
        }
        if (_control) Block(pm, false);
        _control = false;
        _kind = Kind.None;
    }

    /// <summary>Her own movement takes over, keeping the momentum (the look carries on).</summary>
    private static void LetGo(PlayerMovement pm, string why)
    {
        if (!_control) return;
        Plugin.L.LogInfo($"Dodge: {why} {(_kind == Kind.Roll ? "rolling" : _kind == Kind.Dive ? "diving" : "stepping")}.");
        _control = false;
        Block(pm, false);
        Carry(_speed, CarryTime);
    }

    /// <summary>Keeps her going the dodge's way for a while, fading out (on top of her own movement).</summary>
    private static void Carry(float speed, float seconds)
    {
        _carrySpeed = Math.Max(0f, speed);
        _carryLeft = _carryTotal = Math.Max(0.05f, seconds);
    }

    /// <summary>
    /// Jump out of the roll: her own movement back this very frame, so the game's jump goes through (canMove is worked
    /// out before its jump check), the jump key shown as pressed now (it may have been pressed earlier in the roll), and
    /// the roll's momentum carried into the jump.
    /// </summary>
    private static void JumpOut(PlayerMovement pm)
    {
        float speed = Math.Max(_speed, JumpMomentum * _distance / _length);
        _control = false;
        Block(pm, false);
        pm.canMove = true;
        Carry(speed, JumpCarry);
        _jumpQueued = false;
        _jumpedOut = true;
        _forceJumpFrame = Time.frameCount;
        Plugin.L.LogInfo($"Dodge: jumped out of the roll at {Progress:P0}, carrying {speed:F1} m/s.");
    }

    /// <summary>A side step cut short by a jump: momentum kept, its look fades out.</summary>
    private static void Cancel(PlayerMovement pm, string why)
    {
        LetGo(pm, why);
        Report();
        _fadeFrom = Pose.StepWeight(Progress);
        _fadeAt = Time.time;
        _fadeDir = _dir;
        _kind = Kind.None;
        _stepDoneAt = -10f;
        _cooldownUntil = Time.time + Math.Max(0f, Plugin.Cooldown.Value);
    }

    /// <summary>Stops everything at once (death, saves, loads).</summary>
    private static void End(PlayerMovement pm, string why)
    {
        if (_kind != Kind.None) Plugin.L.LogInfo($"Dodge: stopped ({why}).");
        Block(pm, false);
        _control = false;
        _kind = Kind.None;
        _carryLeft = 0f;
        _fadeAt = -1f;
    }

    /// <summary>Before saves and loads.</summary>
    public static void Stop(string why)
    {
        if (_kind == Kind.None && _carryLeft <= 0f) return;
        PlayerMovement pm = null;
        try
        {
            foreach (var m in UnityEngine.Object.FindObjectsOfType<PlayerMovement>())
                if (Util.Alive(m) && m.Pointer == _pm) pm = m;
        }
        catch { }
        if (pm is not null) End(pm, why);
        else
        {
            _kind = Kind.None;
            _control = _blocking = false;
            _carryLeft = 0f;
        }
    }

    private static void Report()
    {
        string what = _kind == Kind.Step ? "side step" : _kind == Kind.Dive ? "dolphin dive" : _fromDive ? "dive roll (after a dolphin dive)" : "roll";
        Plugin.L.LogInfo($"Dodge: {what} {Side(_dir)}, {_moved:F1} m in {_t:F2} s" +
                         (_jumpedOut ? ", jumped out" : "") + (_evaded > 0 ? $", {_evaded} hit(s) dodged." : "."));
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Which way she dodges, from the movement keys (relative to the view).</summary>
    private static Vector3 InputDirection(PlayerMovement pm)
    {
        float x = Axis(pm.horizontalBind), z = Axis(pm.verticalBind);
        if (x == 0f && z == 0f) x = _lastSide; // no direction: the side she last moved toward
        return ViewDirection(pm, x, z);
    }

    /// <summary>The direction the movement keys point right now, if any are held (for a roll after a side step).</summary>
    private static bool HeldDirection(PlayerMovement pm, out Vector3 dir)
    {
        float x = Axis(pm.horizontalBind), z = Axis(pm.verticalBind);
        dir = default;
        if (x == 0f && z == 0f) return false;
        dir = ViewDirection(pm, x, z);
        return true;
    }

    /// <summary>Level direction from the keys (x = right, z = forward), relative to where she looks.</summary>
    private static Vector3 ViewDirection(PlayerMovement pm, float x, float z)
    {
        var view = Util.Alive(pm.cameraTransform) ? pm.cameraTransform : (Util.Alive(Camera.main) ? Camera.main.transform : pm.transform);
        var fwd = view.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = pm.transform.forward;
        fwd.Normalize();
        var right = Vector3.Cross(Vector3.up, fwd);
        var d = right * x + fwd * z;
        return d.sqrMagnitude > 1e-4f ? d.normalized : right;
    }

    private static string Side(Vector3 d)
    {
        var pm = Player;
        var view = Util.Alive(pm) && Util.Alive(pm.cameraTransform) ? pm.cameraTransform : null;
        if (view is null) return "";
        var fwd = view.forward;
        fwd.y = 0f;
        float a = Vector3.SignedAngle(fwd, d, Vector3.up);
        return a switch
        {
            > -30f and < 30f => "forward",
            >= 30f and <= 150f => "right",
            <= -30f and >= -150f => "left",
            _ => "back",
        };
    }

    /// <summary>A movement axis from its keys (-1, 0, 1), or from the game's value (controllers).</summary>
    private static float Axis(Axisbind a)
    {
        if (a is null) return 0f;
        try
        {
            float v = (AnyHeld(a.pos) ? 1f : 0f) - (AnyHeld(a.neg) ? 1f : 0f);
            if (v == 0f)
            {
                float g = a.getValue();
                if (Math.Abs(g) > 0.35f) v = Math.Sign(g);
            }
            return v;
        }
        catch { return 0f; }
    }

    private static bool AnyHeld(Il2CppStructArray<KeyCode> codes)
    {
        if (codes is null) return false;
        for (int i = 0; i < codes.Length; i++)
        {
            var k = codes[i];
            if (k != KeyCode.None && Input.GetKey(k)) return true;
        }
        return false;
    }

    private static bool Pressed(Keybind k)
    {
        try { return k is not null && k.justNowDown(); }
        catch { return false; }
    }

    /// <summary>Warns (once per key) if the dodge key is also one of the game's keys.</summary>
    private static void CheckKey()
    {
        var key = Plugin.Key.Value;
        if (key == _checkedKey) return;
        _checkedKey = key;
        try
        {
            var clashes = new List<string>();
            var binds = KeybindManager.binds;
            if (binds != null)
                foreach (var kv in binds)
                    if (kv.Value != null && kv.Value.keyIsConflicting(key)) clashes.Add(kv.Key);
            var axes = KeybindManager.axisBinds;
            if (axes != null)
                foreach (var kv in axes)
                    if (kv.Value != null && kv.Value.keyIsConflicting(key)) clashes.Add(kv.Key);
            if (clashes.Count > 0)
                Plugin.L.LogWarning($"Dodge key {key} is also the game's '{string.Join("', '", clashes)}' key, so it does both. " +
                                    "Change [Dodge] Key, or that key in the game's controls.");
            else
                Plugin.L.LogInfo($"Dodge key: {key} (not one of the game's keys).");
        }
        catch (Exception e) { Util.Warn("key-check", e); }
    }

    /// <summary>Pauses / resumes her own walking (the game's PlayerMovement.movementBlockers).</summary>
    private static void Block(PlayerMovement pm, bool on)
    {
        if (on == _blocking || !Util.Alive(pm)) return;
        if (!Util.Alive(_blocker))
        {
            _blocker = new GameObject("DodgeMod.Blocker");
            UnityEngine.Object.DontDestroyOnLoad(_blocker);
            _blocker.hideFlags = HideFlags.HideAndDontSave;
        }
        if (on) pm.UnallowMovement(_blocker);
        else pm.AllowMovement(_blocker);
        _blocking = on;
    }
}

/// <summary>
/// The dodge's sounds: one of her own footstep sounds of the ground she's on (FootStep.footsteps, which the game fills
/// from the surface she last stepped on), played once at the push-off, when she hits the ground rolling and when she
/// gets up; on our own non-positional sources in her footsteps' mixer group (the game's effects volume).
/// </summary>
internal static class Thud
{
    private static readonly AudioSource[] Sources = new AudioSource[4];
    private static int _next;
    private static bool _reported;
    private static FootStep _steps;

    /// <summary>Plays one of her footsteps, or the given clip (the side step's own sounds), in her footsteps' mixer group.</summary>
    public static void Play(PlayerMovement pm, float volume, float pitch, AudioClip own = null)
    {
        if (!Plugin.SoundOn.Value) return;
        try
        {
            var steps = Steps(pm);
            var clips = Util.Alive(steps) ? steps.footsteps : null;
            AudioClip clip = Util.Alive(own) ? own : clips != null && clips.Length > 0 ? clips[UnityEngine.Random.Range(0, clips.Length)] : null;
            var group = Util.Alive(steps) && Util.Alive(steps.aSource) ? steps.aSource.outputAudioMixerGroup : null;
            if (!_reported)
            {
                _reported = true;
                Plugin.L.LogInfo(Util.Alive(clip)
                    ? $"Dodge sound: her footsteps ('{clip.name}'), mixer group '{(Util.Alive(group) ? group.name : "none")}'."
                    : "Dodge sound: no footstep sounds yet (she hasn't taken a step on this ground).");
            }
            if (!Util.Alive(clip)) return;
            ref var s = ref Sources[_next];
            _next = (_next + 1) % Sources.Length;
            if (!Util.Alive(s))
            {
                var go = new GameObject("DodgeMod.Sound");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.hideFlags = HideFlags.HideAndDontSave;
                s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.spatialBlend = 0f;
                s.priority = 32;
            }
            s.outputAudioMixerGroup = Util.Alive(group) ? group : null;
            s.clip = clip;
            s.pitch = pitch * UnityEngine.Random.Range(0.95f, 1.05f);
            s.volume = Mathf.Clamp01(volume * Plugin.Volume.Value);
            s.Play();
        }
        catch (Exception e) { Util.Warn("sound", e); }
    }

    private static FootStep Steps(PlayerMovement pm)
    {
        if (!Util.Alive(pm)) return null;
        if (Util.Alive(pm.footst)) return pm.footst;
        if (!Util.Alive(_steps) || !Util.IsUnder(_steps.transform, pm.transform))
        {
            _steps = null;
            foreach (var f in pm.GetComponentsInChildren<FootStep>(true))
                if (Util.Alive(f) && f.isPlayer) _steps = f;
        }
        return _steps;
    }
}

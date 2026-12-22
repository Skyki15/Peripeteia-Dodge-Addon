using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace DodgeMod;

/// <summary>
/// How a dodge looks. Applied after the game has placed everything for the frame (CameraPivot.LateUpdate postfix, before
/// other mods' postfixes) and taken back out before the game's next update (PlayerMovement.Update and CameraPivot.Update
/// prefixes), so the game never sees it. The game has no dodge animations, so her skeleton (the humanoid
/// IKControl.animator, 'UpperMesh') is posed:
///  - side step: she leans into the step (about the ground under her), the lead leg reaching out, the other pushing off;
///  - dive roll, head first like a forward roll: in third person she turns toward the way she rolls (a backward roll
///    when that's behind her), pushes off from a lunge, leaps into a dive at about her hip height (legs straight back,
///    arms reaching forward when her hands are free), catches the floor with her hands, rolls over her shoulders tucked
///    up (chin in), and comes up through a crouch;
///  - dolphin dive (dodge in the air): the roll's own dive, played as far as the tilt of her flight (leaning back into
///    the leap while she rises, level at the top, head first reaching for the floor coming down), so landing, the roll
///    carries on from the same frame. In third person she's also arched (chest up) and looks ahead, her legs trail a
///    little apart with the knees bent (one more than the other, slowly trading), her arms reach ahead with the elbows
///    bent, one ahead of the other; all of it fades out as the roll takes over;
///  - the same dive, or a forward roll on the ground, with a gun drawn (third person): she flies (or leaps) on her
///    side, chest toward the aim, the gun staying where
///    the game aims it (her hands kept on its grips, her head turned to look along it), so she can shoot; landing, she
///    comes down on her lower shoulder and rolls over it across her back, the gun carried with her, and gets up.
/// The whole body turns about her hips (the hips bone carries the skeleton); then it's moved up or down so that her
/// lowest point (a foot, her hands, her back, her head...) is where her feet were; in the push-off and the leap her
/// hips are held up at the dive's height instead (never letting anything through the floor). The weapons
/// (CameraPivot.UpperPivot) get the same turn and move, so her hands stay on them; in first person the camera too, so
/// the view rolls over with her (FirstPersonCamera = Roll) or only tilts (Tilt).
/// </summary>
internal static class Pose
{
    private struct Saved
    {
        public Transform T;
        public Vector3 Pos, SetPos;
        public Quaternion Rot, SetRot;
    }

    private enum LegPose { Lunge, Dive, Tuck, Crouch }

    private static readonly List<Saved> Changed = new();

    /// <summary>First person: how far the view dips while she flies in a dolphin dive (degrees).</summary>
    private const float DiveViewDip = 25f;

    // The dolphin dive's flight (third person): her back arched (degrees, chest up), her head up to look ahead (degrees),
    // and her knees trading a little of their bend every FlutterPeriod seconds.
    private const float DiveArch = 18f, DiveLookUp = 30f, FlutterPeriod = 0.9f;

    // The dive with a gun: how much of the arch she keeps, how far her head turns to look along the gun (degrees), and
    // how close (m) a hand must be to its grip (the game's hand IK goal) to count as holding the gun.
    private const float GunArch = 0.35f, GunLookMax = 70f, GripReach = 0.12f;
    // A roll on the ground with a gun: how far into it her shoulder meets the floor (the roll's hands-down part).
    private const float GroundLandU = 0.40f;
    private static int _gunDive = -1;          // the dive the side was picked for
    private static float _gunSide = -1f;       // +1: chest to the right of the dive (left side down), -1: the other way
    private static float _gunRoll, _gunRollLand;

    // Roll angle (degrees, head toward the roll) through the roll: push-off, leap, hands to the floor, roll over, get up.
    private static readonly float[] RollU = { 0f, 0.1f, 0.34f, 0.46f, 0.74f, 1f };
    private static readonly float[] RollA = { 0f, 40f, 90f, 135f, 320f, 360f };
    // Backward roll: sit back, roll over the shoulders, get up.
    private static readonly float[] BackU = { 0f, 0.22f, 0.45f, 0.75f, 1f };
    private static readonly float[] BackA = { 0f, 35f, 140f, 320f, 360f };

    private static Animator _anim;
    private static Transform _hips, _lThigh, _lShin, _lFoot, _rThigh, _rShin, _rFoot, _neck, _head;
    private static Transform _lArm, _lForearm, _lHand, _rArm, _rForearm, _rHand;
    private static Transform _spine, _chest, _upperChest; // any of them can be missing
    private static readonly List<(Transform t, float r)> Points = new(); // body parts that can touch the floor, with their thickness

    // ------------------------------------------------------------------ restore

    /// <summary>Takes last frame's changes back out (before the game's next update).</summary>
    public static void Restore()
    {
        for (int i = Changed.Count - 1; i >= 0; i--)
        {
            var s = Changed[i];
            if (!Util.Alive(s.T)) continue;
            if ((s.T.localPosition - s.SetPos).sqrMagnitude < 1e-10f) s.T.localPosition = s.Pos;
            if (Same(s.T.localRotation, s.SetRot)) s.T.localRotation = s.Rot;
        }
        Changed.Clear();
    }

    private static void Remember(Transform t)
    {
        foreach (var s in Changed)
            if (s.T.Pointer == t.Pointer) return;
        Changed.Add(new Saved { T = t, Pos = t.localPosition, Rot = t.localRotation });
    }

    /// <summary>Notes how we left everything (only what still looks like that gets restored).</summary>
    private static void Seal()
    {
        for (int i = 0; i < Changed.Count; i++)
        {
            var s = Changed[i];
            if (!Util.Alive(s.T)) continue;
            s.SetPos = s.T.localPosition;
            s.SetRot = s.T.localRotation;
            Changed[i] = s;
        }
    }

    // ------------------------------------------------------------------ CameraPivot.LateUpdate postfix

    public static void Apply(CameraPivot cp)
    {
        var pm = Dodge.Player;
        if (!Util.Alive(pm) || !Util.Alive(cp) || pm.camPivot is null || pm.camPivot.Pointer != cp.Pointer) return;
        var kind = Dodge.Current;
        float fade = Dodge.StepFade(out var fadeDir);
        if (kind == Dodge.Kind.None && fade <= 0f) return;

        bool fp = cp.isInFirstPerson;
        var fpMode = Plugin.FirstPerson.Value;
        if (fp ? fpMode == FirstPersonCamera.Off : !Plugin.BodyPose.Value) return;
        var anim = Util.Alive(pm.IK) ? pm.IK.animator : null;
        if (!Util.Alive(anim) || !anim.isHuman || !Bones(anim)) return;

        try { Place(cp, pm, kind, fade, fadeDir, fp, fpMode); }
        finally { Seal(); }
    }

    private static void Place(CameraPivot cp, PlayerMovement pm, Dodge.Kind kind, float fade, Vector3 fadeDir, bool fp,
                              FirstPersonCamera fpMode)
    {
        float u = Dodge.Progress;
        // The dolphin dive's flight holds the roll's dive frame; its landing is the roll from there on.
        bool roll = kind == Dodge.Kind.Roll || kind == Dodge.Kind.Dive;
        var d = Dodge.Direction;
        float stepW = kind == Dodge.Kind.Step ? StepWeight(u) : 0f;
        var stepDir = d;
        if (fade > stepW)
        {
            stepW = fade;
            stepDir = fadeDir;
        }

        var up = Vector3.up;
        float lowestAnim = Lowest();
        var facing = Facing(pm);
        var hipsPos = _hips.position;
        var ground = new Vector3(hipsPos.x, lowestAnim, hipsPos.z);
        float standing = Math.Max(0.3f, hipsPos.y - lowestAnim); // her hip height above the floor, as animated

        // A gun in her hands in a dolphin dive or a (forward) roll on the ground, third person: she turns onto her side,
        // chest to the aim, and the gun stays where the game aims it (as much as aimW: easing in, and out as her shoulder
        // meets the floor at landU) with her hands kept on it.
        GunHold hold = default;
        float aimW = 0f, tuckW = 0f, entry = 0f, landU = Dodge.DiveLike ? Dodge.DiveLandU : GroundLandU;
        bool inAir = false;
        bool backRoll = !Dodge.DiveLike && Vector3.Dot(facing, d) < -0.34f;
        if (!fp && roll && !backRoll && HoldsGun(pm) && Util.Alive(cp.UpperPivot))
        {
            hold = Grab(pm, cp);
            // Still in the air: the dive's flight, or a roll's push-off and leap until her shoulder reaches the floor.
            inAir = kind == Dodge.Kind.Dive || (!Dodge.DiveLike && u < landU);
            entry = kind == Dodge.Kind.Dive ? Smooth(Dodge.DiveTime / 0.15f) : Smooth((u - 0.03f) / 0.1f);
            if (hold.On && inAir) aimW = entry;
            else if (hold.On)
            {
                // Down: the aim lets go at once; rolling over, the gun is tucked along her front (muzzle to her feet,
                // away from the floor) until she comes up.
                aimW = 1f - Smooth((u - landU) / 0.08f);
                tuckW = Smooth((u - landU) / 0.1f) * (1f - Smooth((u - 0.7f) / 0.15f));
            }
        }

        // Everything moves the same way: x -> Q * x + T.
        var Q = Quaternion.identity;
        var T = Vector3.zero;

        // 1. The side step's lean, about the ground under her (her head toward the step).
        if (stepW > 0f)
        {
            float deg = (fp ? Plugin.CameraTilt.Value : Plugin.Lean.Value) * stepW;
            Q = Quaternion.AngleAxis(deg, Vector3.Cross(up, stepDir));
            T = ground - Q * ground;
        }

        // 2. The roll, about her hips: head toward the roll (in third person turned to face it first).
        bool back = false;
        if (roll)
        {
            // More than ~110 degrees from where she faces: a backward roll (a dive always turns to go head first).
            back = !Dodge.DiveLike && Vector3.Dot(facing, d) < -0.34f;
            float angle = fp && fpMode == FirstPersonCamera.Tilt
                ? 18f * Bump(u, 0.05f, 0.95f)
                : Curve(u, back ? BackU : RollU, back ? BackA : RollA);
            if (fp && fpMode == FirstPersonCamera.Roll && Dodge.DiveLike)
            {
                // First person: while she flies the view only dips (she has to see where she's going); it rolls over
                // with her once she lands.
                float flight = Math.Min(angle, DiveViewDip);
                angle = kind == Dodge.Kind.Dive ? flight : Mathf.Lerp(flight, angle, Smooth((u - Dodge.DiveLandU) / 0.1f));
            }
            var yaw = Quaternion.identity;
            if (!fp) yaw = Quaternion.AngleAxis(Vector3.SignedAngle(facing, back ? -d : d, up) * YawBlend(u), up);
            // With a gun: turned further before she tips over, so she flies on her side (chest to the aim); landing, that
            // unwinds into a roll over her lower shoulder.
            if (hold.On) yaw = Quaternion.AngleAxis(GunRoll(d, hold.Aim, inAir, entry, u, landU), up) * yaw;
            var turn = Quaternion.AngleAxis(angle, Vector3.Cross(up, d)) * yaw;
            var pivot = Q * hipsPos + T;
            T = turn * T + pivot - turn * pivot;
            Q = turn * Q;
        }
        Move(_hips, Q, T);

        // 3. Legs and head, in her own (turned) frame. Flying in a dolphin dive (third person) she's also arched, looks
        //    ahead, and her knees and elbows bend.
        var U = Q * up;
        var F = Q * facing;
        var S = Vector3.Cross(U, F); // her right
        if (stepW > 0f) StepLegs(Q * stepDir, U, stepW);
        Bend arch = default;
        if (roll)
        {
            float fw = fp ? 0f : FlightWeight(kind, u);
            if (fw > 0f) arch = Arch(DiveArch * (hold.On ? GunArch : 1f) * fw * (1f - 0.7f * Smooth((u - 0.34f) / 0.06f)), S); // rounding for the roll
            bool rightFront = RightFront(d);
            RollLegs(u, back, U, F, S, d, rightFront, fw);
            // The arms reach from her chest, so they go with its arch.
            if (!back && FreeHands(pm)) Arms(u, arch.On ? arch.Turn * U : U, arch.On ? arch.Turn * F : F, S, fw, !rightFront);
            if (fw > 0f && !hold.On) Nod(-DiveLookUp * fw * (1f - 0.5f * Smooth((u - 0.34f) / 0.06f)), S); // chin up, less near the floor
            // Rolling over her shoulder with a gun: her head tipped toward the upper shoulder, away from the floor.
            if (hold.On && !inAir) Nod(ShoulderTilt(u, landU), F);
        }

        // 4. Up or down so that her lowest point is where her feet were. Through the push-off and the leap her hips are
        //    held at the dive's height instead (a little lower in the lunge), as long as nothing goes through the floor.
        float shift = lowestAnim - Lowest();
        if (roll && !back)
        {
            float air = AirWeight(u);
            if (air > 0f)
            {
                float hipsAt = lowestAnim + standing * (1f - 0.08f * Bump(u, 0f, 0.1f)) +
                               Math.Max(0f, Plugin.DiveHeight.Value) * Bump(u, 0.08f, 0.42f);
                shift += air * Math.Max(0f, hipsAt - (_hips.position.y + shift));
            }
        }
        shift = Math.Clamp(shift, -1.3f, 0.8f);
        _hips.position += up * shift;
        T += up * shift;

        // 5. Her weapons with her (her hands stay on them), also with her chest when she's arched; in first person the
        //    camera as well. A gun in a dive stays aimed instead (as much as aimW), her hands put back on it, and she
        //    looks along it.
        if (hold.On && (aimW > 0f || tuckW > 0f))
        {
            AimGun(cp.UpperPivot, hold, Q, T, arch, up * shift, aimW, tuckW, U, F, S);
            LookAlong(hold, aimW);
        }
        else
        {
            Move(cp.UpperPivot, Q, T);
            Follow(cp.UpperPivot, arch, up * shift);
        }
        if (fp)
        {
            var cam = Util.Alive(cp.AttachedCam) ? cp.AttachedCam : Camera.main;
            if (Util.Alive(cam)) Move(cam.transform, Q, T);
        }
    }

    /// <summary>How far into its lean a side step is (0..1) at <paramref name="u"/> through it.</summary>
    public static float StepWeight(float u) =>
        u < 0.3f ? Smooth(u / 0.3f) : u < 0.6f ? 1f : 1f - Smooth((u - 0.6f) / 0.4f);

    private static float YawBlend(float u) =>
        u < 0.12f ? Smooth(u / 0.12f) : u > 0.82f ? 1f - Smooth((u - 0.82f) / 0.18f) : 1f;

    /// <summary>How much her hips are held up (the push-off and the leap), letting go as her hands reach the floor.</summary>
    private static float AirWeight(float u) => u < 0.34f ? 1f : 1f - Smooth((u - 0.34f) / 0.12f);

    /// <summary>
    /// How much of the dolphin dive's flight look is on: all of it in the air (after a moment), fading out as the roll it
    /// lands in takes over.
    /// </summary>
    private static float FlightWeight(Dodge.Kind kind, float u) =>
        kind == Dodge.Kind.Dive ? Smooth(Dodge.DiveTime / 0.12f)
        : kind == Dodge.Kind.Roll && Dodge.DiveLike ? 1f - Smooth((u - Dodge.DiveLandU) / 0.1f)
        : 0f;

    /// <summary>
    /// How far into the forward roll its turn reaches <paramref name="degrees"/> (up to her hands on the floor, 135):
    /// the dolphin dive plays the roll's own dive as far as the tilt of her flight.
    /// </summary>
    public static float RollProgressAt(float degrees)
    {
        if (degrees <= 0f) return 0f;
        float lo = 0f, hi = RollU[3];
        if (degrees >= RollA[3]) return hi;
        for (int i = 0; i < 20; i++)
        {
            float mid = 0.5f * (lo + hi);
            if (Curve(mid, RollU, RollA) < degrees) lo = mid;
            else hi = mid;
        }
        return 0.5f * (lo + hi);
    }

    /// <summary>Nothing in her hands (no weapon drawn): her arms can reach out in the dive.</summary>
    private static bool FreeHands(PlayerMovement pm)
    {
        try
        {
            var shooter = pm.playerShoot;
            if (Util.Alive(shooter))
            {
                var held = shooter.currentlyHeld;
                if (Util.Alive(held) && held.gameObject.activeInHierarchy) return false;
                var gun = shooter.AttachedGun;
                if (Util.Alive(gun) && gun.gameObject.activeInHierarchy) return false;
            }
            var ik = pm.IK;
            return !(Util.Alive(ik) && ik.layerWt > 0.5f); // the game's "holding a weapon" arms
        }
        catch { return false; }
    }

    // ------------------------------------------------------------------ the dive with a gun

    /// <summary>The gun (CameraPivot.UpperPivot) and her hands on it, as the game placed them this frame.</summary>
    private struct GunHold
    {
        public bool On, Right, Left;          // holding it; which hands are on its grips
        public Vector3 Pos, Aim, Shoulders;   // the gun pivot, where she aims (the camera's forward), her shoulders' middle
        public Quaternion Rot, Head;          // the gun pivot's turn, her head's
        public Vector3 RightAt, LeftAt;       // the hands, in the gun pivot's frame
        public Quaternion RightRot, LeftRot;
    }

    /// <summary>A gun drawn (not empty hands or a melee weapon).</summary>
    private static bool HoldsGun(PlayerMovement pm)
    {
        try
        {
            var shooter = pm.playerShoot;
            var gun = Util.Alive(shooter) ? shooter.AttachedGun : null;
            return Util.Alive(gun) && gun.gameObject.activeInHierarchy;
        }
        catch { return false; }
    }

    private static GunHold Grab(PlayerMovement pm, CameraPivot cp)
    {
        var gun = cp.UpperPivot;
        var cam = Util.Alive(cp.AttachedCam) ? cp.AttachedCam.transform : Util.Alive(Camera.main) ? Camera.main.transform : null;
        if (cam is null || _lArm is null || _rArm is null || _lForearm is null || _rForearm is null || _lHand is null ||
            _rHand is null || !Util.Alive(_head))
            return default;
        var h = new GunHold
        {
            On = true,
            Pos = gun.position,
            Rot = gun.rotation,
            Aim = cam.forward,
            Shoulders = 0.5f * (_lArm.position + _rArm.position),
            Head = _head.rotation,
        };
        var ik = pm.IK;
        if (Util.Alive(ik))
        {
            h.Right = OnGrip(_rHand, ik.rightHandObj);
            h.Left = OnGrip(_lHand, ik.leftHandObj) || OnGrip(_lHand, ik.weaponGrabPoint);
        }
        var inv = Quaternion.Inverse(h.Rot);
        h.RightAt = inv * (_rHand.position - h.Pos);
        h.RightRot = inv * _rHand.rotation;
        h.LeftAt = inv * (_lHand.position - h.Pos);
        h.LeftRot = inv * _lHand.rotation;
        return h;
    }

    /// <summary>The hand is on its grip (the game's hand IK goal), give or take a few centimetres.</summary>
    private static bool OnGrip(Transform hand, Transform grip) =>
        Util.Alive(grip) && (hand.position - grip.position).sqrMagnitude < GripReach * GripReach;

    /// <summary>
    /// How far she's turned (degrees about the vertical, before she tips over) to fly on her side with her chest toward
    /// the aim: + puts her chest to the right of the dive (left side down), - to the left. The side is the one the aim is
    /// on when the dive or roll starts (right side down when it's straight ahead or behind) and stays for it; aiming down
    /// turns her chest down a little, aiming up a little up, and diving away from the aim turns her partly onto her back.
    /// <paramref name="entry"/> eases it in. Once her shoulder is down (<paramref name="landU"/>), it unwinds to under half
    /// (rolling over her lower shoulder, across her back) and to nothing as she gets up.
    /// </summary>
    private static float GunRoll(Vector3 d, Vector3 aim, bool flight, float entry, float u, float landU)
    {
        if (!flight)
        {
            float k = u < 0.62f
                ? Mathf.Lerp(1f, 0.45f, Smooth((u - landU) / 0.1f))
                : 0.45f * (1f - Smooth((u - 0.62f) / 0.2f));
            return _gunRollLand * k;
        }
        var right = Vector3.Cross(Vector3.up, d);
        bool fresh = Dodge.Count != _gunDive;
        if (fresh)
        {
            _gunDive = Dodge.Count;
            _gunSide = Vector3.Dot(aim, right) > 0.2f ? 1f : -1f;
        }
        var flat = Vector3.ProjectOnPlane(aim, Vector3.up);
        float away = flat.sqrMagnitude > 1e-4f ? Smooth((-Vector3.Dot(flat.normalized, d) - 0.5f) / 0.4f) : 0f;
        float pitch = Mathf.Asin(Mathf.Clamp(aim.y, -1f, 1f)) * Mathf.Rad2Deg;
        float target = _gunSide * (90f + Math.Clamp(pitch, -40f, 25f) * (1f - away) + 45f * away);
        _gunRoll = fresh ? target : _gunRoll + (target - _gunRoll) * (1f - MathF.Exp(-Time.deltaTime / 0.12f));
        _gunRollLand = _gunRoll * entry;
        return _gunRollLand;
    }

    /// <summary>
    /// The gun in a dive: turned as the game aims it (as much as <paramref name="w"/>, else carried with her body), as far
    /// from her shoulders as it was and a little off her chest (more when she dives the way she aims, so it passes beside
    /// her face, not through her head). Rolling (<paramref name="tuck"/>) the carried gun is turned along her front, muzzle
    /// toward her feet, and drawn in. Her hands are put back on its grips.
    /// </summary>
    private static void AimGun(Transform gun, GunHold h, Quaternion Q, Vector3 T, Bend arch, Vector3 shift, float w,
                               float tuck, Vector3 U, Vector3 F, Vector3 S)
    {
        var shoulders = 0.5f * (_lArm.position + _rArm.position);
        var carried = Q * h.Pos + T;
        var carriedRot = Q * h.Rot;
        if (arch.On)
        {
            carried = arch.Turn * (carried - (arch.From + shift)) + arch.To + shift;
            carriedRot = arch.Turn * carriedRot;
        }
        if (tuck > 0f)
        {
            var t = Quaternion.AngleAxis(90f * tuck, S); // her front (F) to her feet (-U)
            carried = shoulders + t * (carried - shoulders) * (1f - 0.5f * tuck);
            carriedRot = t * carriedRot;
        }
        var aimed = h.Pos + (shoulders - h.Shoulders) + F * (0.06f + 0.12f * Math.Max(0f, Vector3.Dot(h.Aim, U)));
        Remember(gun);
        gun.position = Vector3.Lerp(carried, aimed, w);
        gun.rotation = Quaternion.Slerp(carriedRot, h.Rot, w);
        if (h.Right) Reach(_rArm, _rForearm, _rHand, gun.position + gun.rotation * h.RightAt, gun.rotation * h.RightRot);
        if (h.Left) Reach(_lArm, _lForearm, _lHand, gun.position + gun.rotation * h.LeftAt, gun.rotation * h.LeftRot);
    }

    /// <summary>
    /// Bends an arm (upper arm, forearm, hand) so the hand is at <paramref name="target"/> turned <paramref name="rot"/>,
    /// the elbow kept on the side it's on (two-bone IK); as close as the arm reaches.
    /// </summary>
    private static void Reach(Transform upper, Transform lower, Transform hand, Vector3 target, Quaternion rot)
    {
        var a = upper.position;
        float la = (lower.position - a).magnitude, lb = (hand.position - lower.position).magnitude;
        var to = target - a;
        float dist = to.magnitude;
        if (la < 1e-3f || lb < 1e-3f || dist < 1e-4f) return;
        var dir = to / dist;
        dist = Mathf.Clamp(dist, Math.Abs(la - lb) + 1e-3f, la + lb - 1e-3f);
        var pole = Vector3.ProjectOnPlane(lower.position - a, dir);
        if (pole.sqrMagnitude < 1e-8f) return;
        pole.Normalize();
        float x = (la * la - lb * lb + dist * dist) / (2f * dist);
        var elbow = a + dir * x + pole * MathF.Sqrt(Math.Max(0f, la * la - x * x));
        Remember(upper);
        Remember(lower);
        Remember(hand);
        upper.rotation = Quaternion.FromToRotation(lower.position - a, elbow - a) * upper.rotation;
        var e = lower.position;
        lower.rotation = Quaternion.FromToRotation(hand.position - e, a + dir * dist - e) * lower.rotation;
        hand.rotation = rot;
    }

    /// <summary>Rolling over her shoulder with a gun: degrees her head tips (about her chest's axis) toward the upper shoulder.</summary>
    private static float ShoulderTilt(float u, float landU) =>
        Math.Sign(-_gunRollLand) * 35f * Smooth((u - landU) / 0.06f) * (1f - Smooth((u - 0.6f) / 0.15f));

    /// <summary>Turns her head (half of it at the neck) from where it faced as animated toward the aim, by up to GunLookMax.</summary>
    private static void LookAlong(GunHold h, float w)
    {
        var face = _head.rotation * Quaternion.Inverse(h.Head) * h.Aim; // as animated she looked along the aim
        float ang = Vector3.Angle(face, h.Aim);
        if (ang < 0.5f || w <= 0f) return;
        var q = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(face, h.Aim), Math.Min(1f, GunLookMax / ang) * w);
        if (Util.Alive(_neck))
        {
            var half = Quaternion.Slerp(Quaternion.identity, q, 0.5f);
            Remember(_neck);
            _neck.rotation = half * _neck.rotation;
            q = half;
        }
        Remember(_head);
        _head.rotation = q * _head.rotation;
    }

    // ------------------------------------------------------------------ legs and head

    /// <summary>Side step: the leg on the step's side reaches out, the other pushes off.</summary>
    private static void StepLegs(Vector3 dir, Vector3 U, float w)
    {
        var D = Vector3.ProjectOnPlane(dir, U);
        if (D.sqrMagnitude < 1e-4f) return;
        D.Normalize();
        bool rightLeads = Vector3.Dot(_rThigh.position - _lThigh.position, D) >= 0f;
        if (rightLeads)
        {
            Leg(_rThigh, _rShin, _rFoot, -U + 0.6f * D, -U + 0.45f * D, w);
            Leg(_lThigh, _lShin, _lFoot, -U - 0.35f * D, -U - 0.45f * D, w);
        }
        else
        {
            Leg(_lThigh, _lShin, _lFoot, -U + 0.6f * D, -U + 0.45f * D, w);
            Leg(_rThigh, _rShin, _rFoot, -U - 0.35f * D, -U - 0.45f * D, w);
        }
    }

    /// <summary>
    /// Roll: a lunge to push off (the leg on the roll's side forward), legs straight back in the dive, tucked up rolling
    /// over, under her coming up; chin in.
    /// </summary>
    private static void RollLegs(float u, bool back, Vector3 U, Vector3 F, Vector3 S, Vector3 dir, bool rightFront, float fw)
    {
        Schedule(u, back, out var a, out var b, out float mix, out float e);
        var level = Vector3.ProjectOnPlane(dir, Vector3.up).normalized;
        // Flying (fw): the front leg's knee bent more than the other's, the two slowly trading a little.
        float sway = fw > 0f ? MathF.Sin(2f * MathF.PI * Dodge.DiveTime / FlutterPeriod) : 0f;
        float more = 0.6f + 0.15f * sway, less = 0.22f - 0.1f * sway;
        RollLeg(_rThigh, _rShin, _rFoot, S, rightFront, a, b, mix, e, U, F, level, fw, rightFront ? more : less);
        RollLeg(_lThigh, _lShin, _lFoot, -S, !rightFront, a, b, mix, e, U, F, level, fw, rightFront ? less : more);
        float nod = back ? 40f * Bump(u, 0.1f, 0.78f) : 35f * Bump(u, 0.32f, 0.82f);
        if (nod > 0.1f) Nod(nod, S);
    }

    /// <summary>Her right leg is the one ahead (or level with the left) going <paramref name="dir"/>.</summary>
    private static bool RightFront(Vector3 dir)
    {
        var level = Vector3.ProjectOnPlane(dir, Vector3.up).normalized;
        return Vector3.Dot(_rThigh.position - _lThigh.position, level) >= -0.01f;
    }

    private static void Schedule(float u, bool back, out LegPose a, out LegPose b, out float mix, out float e)
    {
        mix = 0f;
        e = 1f;
        a = b = LegPose.Tuck;
        if (!back)
        {
            if (u < 0.1f)
            {
                a = b = LegPose.Lunge;
                e = Smooth(u / 0.06f);
                return;
            }
            if (u < 0.18f)
            {
                a = LegPose.Lunge;
                b = LegPose.Dive;
                mix = Smooth((u - 0.1f) / 0.08f);
                return;
            }
            if (u < 0.38f)
            {
                a = b = LegPose.Dive;
                return;
            }
            if (u < 0.5f)
            {
                a = LegPose.Dive;
                mix = Smooth((u - 0.38f) / 0.12f);
                return;
            }
        }
        else if (u < 0.2f)
        {
            e = Smooth(u / 0.2f);
            return;
        }
        if (u < 0.7f) return;
        if (u < 0.86f)
        {
            b = LegPose.Crouch;
            mix = Smooth((u - 0.7f) / 0.16f);
            return;
        }
        a = b = LegPose.Crouch;
        e = 1f - Smooth((u - 0.86f) / 0.14f);
    }

    private static void RollLeg(Transform thigh, Transform shin, Transform foot, Vector3 side, bool front, LegPose a, LegPose b,
                                float mix, float e, Vector3 U, Vector3 F, Vector3 level, float fw, float bend)
    {
        Dirs(a, U, F, side, front, level, out var ta, out var sa);
        Dirs(b, U, F, side, front, level, out var tb, out var sb);
        var t = Vector3.Lerp(ta, tb, mix);
        var s = Vector3.Lerp(sa, sb, mix);
        if (fw > 0f)
        {
            // Flying: trailing a little apart, the knee bent by <bend> (the heel up behind her).
            t = Vector3.Lerp(t.normalized, (-U - 0.1f * F + 0.12f * side).normalized, fw);
            s = Vector3.Lerp(s.normalized, (-U - bend * F + 0.07f * side).normalized, fw);
            e = Math.Max(e, fw);
        }
        Leg(thigh, shin, foot, t, s, e);
    }

    /// <summary>
    /// Thigh (hip to knee) and shin (knee to ankle) directions of a leg pose: in her frame (U up her body, F her front),
    /// the lunge in the world's (straight down, <paramref name="level"/> the way she rolls).
    /// </summary>
    private static void Dirs(LegPose p, Vector3 U, Vector3 F, Vector3 side, bool front, Vector3 level, out Vector3 thigh,
                             out Vector3 shin)
    {
        var down = Vector3.down;
        switch (p)
        {
            case LegPose.Lunge when front: // knee forward, foot under her
                thigh = (down + 0.55f * level).normalized;
                shin = (down - 0.1f * level).normalized;
                break;
            case LegPose.Lunge: // stretched out behind her, pushing off
                thigh = (down - 0.45f * level).normalized;
                shin = (down - 0.65f * level).normalized;
                break;
            case LegPose.Dive: // straight back along her body, together, knees slightly bent
                thigh = (-U - 0.12f * F + 0.04f * side).normalized;
                shin = (-U - 0.3f * F + 0.04f * side).normalized;
                break;
            case LegPose.Tuck: // knees to her chest, heels to her seat
                thigh = (0.85f * F + 0.5f * U + 0.1f * side).normalized;
                shin = (-0.9f * U - 0.35f * F + 0.05f * side).normalized;
                break;
            default: // crouch: feet under her, knees well bent
                thigh = (0.9f * F - 0.35f * U + 0.12f * side).normalized;
                shin = (-0.85f * U - 0.5f * F).normalized;
                break;
        }
    }

    // ------------------------------------------------------------------ arms (free hands only)

    /// <summary>
    /// Dive with empty hands: arms come up from the push-off to reach forward over her head in the leap, then down to
    /// catch the floor, then back to how she holds them as she rolls over.
    /// </summary>
    private static void Arms(float u, Vector3 U, Vector3 F, Vector3 S, float fw, bool rightLeads)
    {
        float e, toFloor = 0f;
        if (u < 0.06f) return;
        if (u < 0.16f) e = Smooth((u - 0.06f) / 0.1f);
        else if (u < 0.34f) e = 1f;
        else if (u < 0.44f)
        {
            e = 1f;
            toFloor = Smooth((u - 0.34f) / 0.1f);
        }
        else if (u < 0.52f)
        {
            e = 1f;
            toFloor = 1f;
        }
        else if (u < 0.62f)
        {
            e = 1f - Smooth((u - 0.52f) / 0.1f);
            toFloor = 1f;
        }
        else return;
        Arm(_rArm, _rForearm, _rHand, S, toFloor, e, U, F, fw, rightLeads);
        Arm(_lArm, _lForearm, _lHand, -S, toFloor, e, U, F, fw, !rightLeads);
    }

    private static void Arm(Transform arm, Transform forearm, Transform hand, Vector3 side, float toFloor, float e, Vector3 U,
                            Vector3 F, float fw, bool lead)
    {
        if (arm is null || forearm is null || hand is null || e <= 0.001f) return;
        // Reaching: along her body past her head, a little to the front and apart. Flying in a dolphin dive (fw): ahead
        // with the elbows a little bent, one arm ahead of the other. Catching: toward her front (the floor).
        var reachUpper = (U + 0.25f * F + 0.12f * side).normalized;
        var reachLower = (U + 0.3f * F + 0.05f * side).normalized;
        if (fw > 0f)
        {
            reachUpper = Vector3.Slerp(reachUpper, (lead ? U + 0.3f * F + 0.1f * side : U + 0.5f * F + 0.24f * side).normalized, fw);
            reachLower = Vector3.Slerp(reachLower, (lead ? U + 0.62f * F + 0.02f * side : U + 0.9f * F + 0.1f * side).normalized, fw);
        }
        var upper = Vector3.Lerp(reachUpper, (U + 0.8f * F + 0.15f * side).normalized, toFloor);
        var lower = Vector3.Lerp(reachLower, (U + 0.95f * F + 0.08f * side).normalized, toFloor);
        Remember(arm);
        Remember(forearm);
        Aim(arm, forearm.position, upper.normalized, e);
        Aim(forearm, hand.position, lower.normalized, e);
    }

    // ------------------------------------------------------------------ helpers

    private static void Leg(Transform thigh, Transform shin, Transform foot, Vector3 thighDir, Vector3 shinDir, float e)
    {
        if (e <= 0.001f) return;
        Remember(thigh);
        Remember(shin);
        Aim(thigh, shin.position, thighDir.normalized, e);
        Aim(shin, foot.position, shinDir.normalized, e);
    }

    /// <summary>How the arch moved her upper chest (her weapons go the same way, so her hands stay on them).</summary>
    private struct Bend
    {
        public bool On;
        public Vector3 From, To;
        public Quaternion Turn;
    }

    /// <summary>Arches her back by <paramref name="degrees"/> (chest up, about her side axis), shared over her spine bones.</summary>
    private static Bend Arch(float degrees, Vector3 S)
    {
        var top = Util.Alive(_upperChest) ? _upperChest : Util.Alive(_chest) ? _chest : Util.Alive(_spine) ? _spine : null;
        if (top is null || degrees < 0.05f) return default;
        var from = top.position;
        var was = top.rotation;
        var bones = new[] { _spine, _chest, _upperChest }; // parent to child
        int n = 0;
        foreach (var b in bones)
            if (Util.Alive(b)) n++;
        var q = Quaternion.AngleAxis(-degrees / n, S);
        foreach (var b in bones)
        {
            if (!Util.Alive(b)) continue;
            Remember(b);
            b.rotation = q * b.rotation;
        }
        return new Bend { On = true, From = from, To = top.position, Turn = top.rotation * Quaternion.Inverse(was) };
    }

    /// <summary>Moves <paramref name="t"/> the way the arch moved her upper chest (with her shifted by <paramref name="shift"/> since).</summary>
    private static void Follow(Transform t, Bend b, Vector3 shift)
    {
        if (!b.On || !Util.Alive(t)) return;
        Remember(t);
        t.position = b.Turn * (t.position - (b.From + shift)) + b.To + shift;
        t.rotation = b.Turn * t.rotation;
    }

    /// <summary>Chin to chest: neck and head turned forward about her side axis.</summary>
    private static void Nod(float degrees, Vector3 S)
    {
        bool neck = Util.Alive(_neck);
        var q = Quaternion.AngleAxis(neck ? degrees * 0.5f : degrees, S);
        if (neck)
        {
            Remember(_neck);
            _neck.rotation = q * _neck.rotation;
        }
        if (Util.Alive(_head))
        {
            Remember(_head);
            _head.rotation = q * _head.rotation;
        }
    }

    /// <summary>Turns a bone (by <paramref name="e"/>) so its child lies along <paramref name="want"/>.</summary>
    private static void Aim(Transform bone, Vector3 childPos, Vector3 want, float e)
    {
        var cur = childPos - bone.position;
        if (cur.sqrMagnitude < 1e-6f) return;
        var q = Quaternion.FromToRotation(cur, want);
        bone.rotation = Quaternion.Slerp(Quaternion.identity, q, e) * bone.rotation;
    }

    private static void Move(Transform t, Quaternion q, Vector3 shift)
    {
        if (!Util.Alive(t)) return;
        Remember(t);
        t.position = q * t.position + shift;
        t.rotation = q * t.rotation;
    }

    // ------------------------------------------------------------------ the skeleton

    private static bool Bones(Animator anim)
    {
        if (Util.Alive(_anim) && _anim.Pointer == anim.Pointer && Util.Alive(_hips)) return true;
        _anim = anim;
        Points.Clear();
        _hips = Bone(anim, HumanBodyBones.Hips);
        _lThigh = Bone(anim, HumanBodyBones.LeftUpperLeg);
        _lShin = Bone(anim, HumanBodyBones.LeftLowerLeg);
        _lFoot = Bone(anim, HumanBodyBones.LeftFoot);
        _rThigh = Bone(anim, HumanBodyBones.RightUpperLeg);
        _rShin = Bone(anim, HumanBodyBones.RightLowerLeg);
        _rFoot = Bone(anim, HumanBodyBones.RightFoot);
        _neck = Bone(anim, HumanBodyBones.Neck);
        _head = Bone(anim, HumanBodyBones.Head);
        _lArm = Bone(anim, HumanBodyBones.LeftUpperArm);
        _lForearm = Bone(anim, HumanBodyBones.LeftLowerArm);
        _lHand = Bone(anim, HumanBodyBones.LeftHand);
        _rArm = Bone(anim, HumanBodyBones.RightUpperArm);
        _rForearm = Bone(anim, HumanBodyBones.RightLowerArm);
        _rHand = Bone(anim, HumanBodyBones.RightHand);
        _spine = Bone(anim, HumanBodyBones.Spine);
        _chest = Bone(anim, HumanBodyBones.Chest);
        _upperChest = Bone(anim, HumanBodyBones.UpperChest);
        foreach (var (b, r) in new[]
                 {
                     (HumanBodyBones.Hips, 0.11f), (HumanBodyBones.Spine, 0.11f), (HumanBodyBones.Chest, 0.12f),
                     (HumanBodyBones.UpperChest, 0.12f), (HumanBodyBones.LeftUpperArm, 0.06f), (HumanBodyBones.RightUpperArm, 0.06f),
                     (HumanBodyBones.LeftLowerArm, 0.05f), (HumanBodyBones.RightLowerArm, 0.05f), (HumanBodyBones.LeftHand, 0.04f),
                     (HumanBodyBones.RightHand, 0.04f), (HumanBodyBones.LeftLowerLeg, 0.06f), (HumanBodyBones.RightLowerLeg, 0.06f),
                     (HumanBodyBones.LeftFoot, 0.08f), (HumanBodyBones.RightFoot, 0.08f), (HumanBodyBones.LeftToes, 0.03f),
                     (HumanBodyBones.RightToes, 0.03f),
                 })
        {
            var t = Bone(anim, b);
            if (t is not null) Points.Add((t, r));
        }
        bool ok = _hips is not null && _lThigh is not null && _lShin is not null && _lFoot is not null &&
                  _rThigh is not null && _rShin is not null && _rFoot is not null;
        if (!ok) _anim = null;
        return ok;
    }

    private static Transform Bone(Animator anim, HumanBodyBones b)
    {
        try
        {
            var t = anim.GetBoneTransform(b);
            return Util.Alive(t) ? t : null;
        }
        catch { return null; }
    }

    /// <summary>Her lowest point: the lowest body part minus its thickness (the skull counted above the head bone).</summary>
    private static float Lowest()
    {
        float low = float.MaxValue;
        foreach (var (t, r) in Points) low = Math.Min(low, t.position.y - r);
        if (_head is not null)
        {
            var along = _neck is not null ? (_head.position - _neck.position).normalized : Vector3.up;
            low = Math.Min(low, (_head.position + along * 0.1f).y - 0.11f);
        }
        return low;
    }

    /// <summary>Which way her hips face (level).</summary>
    private static Vector3 Facing(PlayerMovement pm)
    {
        var right = _rThigh.position - _lThigh.position;
        right.y = 0f;
        if (right.sqrMagnitude > 1e-4f) return Vector3.Cross(right.normalized, Vector3.up).normalized;
        var f = pm.transform.forward;
        f.y = 0f;
        return f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
    }

    // ------------------------------------------------------------------ curves

    private static float Smooth(float x) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(x));

    /// <summary>A half sine from <paramref name="a"/> to <paramref name="b"/>, 0 outside.</summary>
    private static float Bump(float u, float a, float b) =>
        u <= a || u >= b ? 0f : MathF.Sin(MathF.PI * (u - a) / (b - a));

    /// <summary>A smooth curve through the keys that never overshoots them (monotone cubic), still at both ends.</summary>
    private static float Curve(float u, float[] ku, float[] kv)
    {
        int n = ku.Length;
        if (u <= ku[0]) return kv[0];
        if (u >= ku[n - 1]) return kv[n - 1];
        int i = 0;
        while (u > ku[i + 1]) i++;
        float h = ku[i + 1] - ku[i];
        float t = (u - ku[i]) / h, t2 = t * t, t3 = t2 * t;
        float m0 = Slope(i, ku, kv), m1 = Slope(i + 1, ku, kv);
        return (2f * t3 - 3f * t2 + 1f) * kv[i] + (t3 - 2f * t2 + t) * h * m0 +
               (-2f * t3 + 3f * t2) * kv[i + 1] + (t3 - t2) * h * m1;
    }

    private static float Slope(int i, float[] ku, float[] kv)
    {
        if (i == 0 || i == ku.Length - 1) return 0f;
        float d0 = (kv[i] - kv[i - 1]) / (ku[i] - ku[i - 1]);
        float d1 = (kv[i + 1] - kv[i]) / (ku[i + 1] - ku[i]);
        return d0 * d1 <= 0f ? 0f : 2f / (1f / d0 + 1f / d1);
    }

    private static bool Same(Quaternion a, Quaternion b) => Math.Abs(a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w) > 0.999999f;

    // ------------------------------------------------------------------ diagnostics

    /// <summary>Writes what the body is made of to the log (once, on the first dodge).</summary>
    public static void Describe(PlayerMovement pm)
    {
        try
        {
            var sb = new StringBuilder("Dodge: body");
            var anim = Util.Alive(pm.IK) ? pm.IK.animator : null;
            if (!Util.Alive(anim)) sb.Append(": no animator");
            else
            {
                sb.Append($" '{PathOf(anim.transform)}' human={anim.isHuman}");
                if (anim.isHuman && Bones(anim))
                    sb.Append($", hips '{_hips.name}' (under '{(_hips.parent is null ? "-" : _hips.parent.name)}'), legs '{_lThigh.name}'/'{_rThigh.name}', " +
                              $"head '{(_head is null ? "-" : _head.name)}', {Points.Count} contact points");
                else sb.Append(", leg bones missing (no pose)");
            }
            var cp = pm.camPivot;
            if (Util.Alive(cp))
                sb.Append($"; camera '{(Util.Alive(cp.AttachedCam) ? PathOf(cp.AttachedCam.transform) : "-")}' " +
                          $"({(cp.isInFirstPerson ? "first" : "third")} person), weapons '{(Util.Alive(cp.UpperPivot) ? PathOf(cp.UpperPivot) : "-")}'");
            Plugin.L.LogInfo(sb.ToString());
        }
        catch (Exception e) { Util.Warn("describe", e); }
    }

    private static string PathOf(Transform t)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < 6 && t is not null; i++, t = t.parent)
            sb.Insert(0, i == 0 ? t.name : t.name + "/");
        if (t is not null) sb.Insert(0, ".../");
        return sb.ToString();
    }
}

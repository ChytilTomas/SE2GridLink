using System.Runtime.CompilerServices;
using Keen.Game2.Client.WorldObjects.Character;
using Keen.VRage.Animation.Client.Animator;
using Keen.VRage.Animation.Client.Data;
using Keen.VRage.Core;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using SE2Core;

namespace SE2GridLink.Game;

/// <summary>
/// Raises the left forearm by turning the arm's joints after the game has animated them, on the player's own character only. It writes
/// nothing while the arm is down. Fixed turns, not IK, so the forearm does not rock while walking; first person adds only a slow sway.
/// The right arm follows the hologram over the left one, with its index finger on a point of the plate.
///
/// The hook runs in the game's animation job; the client tick gives it the values below.
/// </summary>
internal static class ArmRaise
{
    private sealed record Order(Entity Who, float Weight, float Twist, Quaternion Sway, WristTuning Tuning, StripPlace Place, float Reach, System.Numerics.Vector3 Tip, System.Numerics.Vector3? LookAt);

    private static readonly Quaternion BodyScapula = new(-0.538f, 0.6673f, 0.4649f, 0.2215f), BodyShoulder = new(-0.5094f, 0.4589f, -0.0543f, 0.7259f),
        BodyElbow = new(0, 0, 0.6335f, 0.7738f), BodyTwist = new(-0.0515f, 0, 0, 0.9987f);
    private const float ModelOffset = 0.1f;     // the game draws the first-person arms this much further forward (AnimatorFirstPerson.def)

    private static readonly string[] RightBones = ["Shoulder_R", "Elbow_R", "ElbowPart1_R", "Wrist_R", .. PointingArm.Fingers.Select(f => f.Bone)];
    private static readonly ConditionalWeakTable<object, int[]> Right = [];     // for each skeleton; empty: it has not all of them

    /// <summary>The right arm, a feature of its own: a fault there must not stop the left one.</summary>
    public static Feature? Finger;

    /// <summary>The head, a feature of its own as well.</summary>
    public static Feature? Head;

    private static Order? _order;
    private static bool _looked, _headless;

    public static void Declare(Feature f) => f.Prefix(typeof(CharacterFirstPersonFixedCameraAnimatorStrategyComponent), "UpdateTransformToMatchCamera", typeof(ArmRaise), nameof(BeforeCamera));

    /// <summary>reach: 0 = the right arm is the game's, 1 = its fingertip is at tip (see Touchpad.Tip). lookAt: the place on the plate the engineer looks at, null in first person.</summary>
    public static void Set(Entity who, float weight, StripPlace place, System.Numerics.Quaternion sway, float reach, System.Numerics.Vector3 tip, System.Numerics.Vector3? lookAt, WristTuning tuning)
    {
        Volatile.Write(ref _order, weight > 0 ? new Order(who, weight, tuning.TwistFor(place), new Quaternion(sway.X, sway.Y, sway.Z, sway.W), tuning, place, reach, tip, lookAt) : null);
    }

    public static void Stop() => Volatile.Write(ref _order, null);

    // Before the game's own step, which then fixes the shoulders to the camera and passes the change on.
    private static void BeforeCamera(CharacterFirstPersonFixedCameraAnimatorStrategyComponent __instance, IRiggedAnimator ____thirdPersonAnimator, int ____1PCameraBoneIndex)
    {
        if (Volatile.Read(ref _order) is not { } order || !ReferenceEquals(order.Who, __instance.Entity))
            return;
        var tuning = order.Tuning;
        var wrist = Turn(tuning.WristTurn);

        IRiggedAnimator arms = __instance;
        var pose = arms.GetPose();
        if (pose.Pipeline.HasInput(PoseStage.PostRagdollIK) && Joints(arms) is { } a)
        {
            var shoulder = new Vector3(tuning.Shoulder[0], tuning.Shoulder[1], tuning.Shoulder[2] + ModelOffset);
            var wanted = new RelativeTransform(pose.GetAbsolute(____1PCameraBoneIndex).Translation + shoulder, order.Sway * Turn(tuning.ShoulderTurn));
            RelativeTransform now = pose.GetAbsolute(a.Shoulder), parent = pose.GetAbsolute(a.Scapula);
            var blended = new RelativeTransform(Vector3.Lerp(now.Position, wanted.Position, order.Weight), Quaternion.Slerp(now.Orientation, wanted.Orientation, order.Weight));
            var back = Quaternion.Inverse(parent.Orientation);
            pose.SetRelative(a.Shoulder, new RelativeTransform(Vector3.Transform(blended.Position - parent.Position, back), back * blended.Orientation));
            pose.SetRelativeOrientationSlerp(a.Elbow, Turn(tuning.ElbowTurn), order.Weight);
            pose.SetRelativeOrientationSlerp(a.Forearm, Quaternion.CreateFromAxisAngle(Vector3.UnitX, order.Twist * MathF.PI / 180), order.Weight);
            pose.SetRelativeOrientationSlerp(a.Wrist, wrist, order.Weight);
            if (order.Reach > 0)
            {
                var from = pose.GetAbsolute(____1PCameraBoneIndex).Translation + new Vector3(tuning.RightShoulder[0], tuning.RightShoulder[1], tuning.RightShoulder[2] + ModelOffset);
                Finger?.Run(() => Point(arms, a.Forearm, order, from));
            }
        }

        var body = ____thirdPersonAnimator.GetPose();       // for third person, and for the shadow in first person
        if (body.Pipeline.HasInput(PoseStage.PostRagdollIK) && Joints(____thirdPersonAnimator) is { } b)
        {
            body.SetRelativeOrientationSlerp(b.Scapula, BodyScapula, order.Weight);
            body.SetRelativeOrientationSlerp(b.Shoulder, BodyShoulder, order.Weight);
            body.SetRelativeOrientationSlerp(b.Elbow, BodyElbow, order.Weight);
            body.SetRelativeOrientationSlerp(b.Forearm, BodyTwist, order.Weight);
            body.SetRelativeOrientationSlerp(b.Wrist, wrist, order.Weight);
            if (order.LookAt is { } look)
                Head?.Run(() => Look(____thirdPersonAnimator, b.Forearm, order, look));
            if (order.Reach > 0)
                Finger?.Run(() => Point(____thirdPersonAnimator, b.Forearm, order, null));
            body.Pipeline.MarkChanged(PoseStage.PostRagdollIK);
        }
    }

    /// <summary>
    /// Turns the head until the eyes look at the place on the plate, from the arm as it has just been set. The game's own component for this
    /// (CharacterHeadAnimatorComponent) is on no engineer, so its step never runs.
    /// </summary>
    private static void Look(IRiggedAnimator rig, int forearm, Order order, System.Numerics.Vector3 at)
    {
        if (rig.Skeleton.TryGetBone("Head1_M") is not { Parent: >= 0 } bone || Emitter.Eyes(rig) is not { } eyes)
        {
            if (!_headless)
                Log.Write("HEAD not possible: Head1_M or an eye is missing");
            _headless = true;
            return;
        }
        var pose = rig.GetPose();
        RelativeTransform before = pose.GetAbsolute(bone.Index), parent = pose.GetAbsolute(bone.Parent);
        for (int i = 0; i < 2; i++)     // the plate faces the eyes, and they move with the head
        {
            RelativeTransform head = pose.GetAbsolute(bone.Index);
            var wanted = ToGame(Gaze.Toward(ToPlain(head.Orientation), Gaze.Straight, ToPlain(head.Position), ToPlain(eyes), ToPlain(OnPlate(rig, forearm, order, at, eyes))));
            pose.SetRelativeOrientation(bone.Index, Quaternion.Normalize(Quaternion.Inverse(parent.Orientation) * Quaternion.Slerp(before.Orientation, wanted, order.Weight)));
            eyes = Emitter.Eyes(rig) ?? eyes;
        }
        if (!_looked)
            Log.Write("HEAD turns to the hologram");
        _looked = true;
    }

    private static Vector3 OnPlate(IRiggedAnimator rig, int forearm, Order order, System.Numerics.Vector3 at, Vector3 eyes)
    {
        var strip = rig.GetPose().GetAbsolute(forearm) * Emitter.ToGame(Strip.OnBone(order.Place));
        var stand = Projection.Face(order.Tuning, ToPlain(strip.Position), ToPlain(strip.Orientation), ToPlain(eyes));
        return strip.Position + Vector3.Transform(Emitter.ToGame(Projection.On(stand, at)), ToGame(stand.Turn));
    }

    /// <summary>Works out where the hologram is, from the left arm as it has just been set, and puts the right fingertip there. from: where the shoulder
    /// goes in first person; the body keeps its own.</summary>
    private static void Point(IRiggedAnimator rig, int forearm, Order order, Vector3? from)
    {
        var bones = Right.GetValue(rig.Skeleton, _ =>
        {
            var found = RightBones.Select(name => rig.Skeleton.TryGetBone(name)?.Index ?? -1).ToArray();
            if (found.Contains(-1))
                Log.Write($"FINGER not possible, bones missing: {string.Join(", ", RightBones.Where((_, i) => found[i] < 0))}");
            return found.Contains(-1) ? [] : found;
        });
        if (bones.Length == 0)
            return;
        var pose = rig.GetPose();
        RelativeTransform arm = pose.GetAbsolute(forearm), shoulder = pose.GetAbsolute(bones[0]), parent = pose.GetAbsolute(rig.Skeleton.TryGetBone(RightBones[0])!.Value.Parent);
        var strip = arm * Emitter.ToGame(Strip.OnBone(order.Place));
        Projection.Stand stand;
        Quaternion plate;
        if (from == null && Emitter.Eyes(rig) is { } eyes)
        {
            stand = Projection.Face(order.Tuning, ToPlain(strip.Position), ToPlain(strip.Orientation), ToPlain(eyes));
            plate = ToGame(stand.Turn);
        }
        else
        {
            stand = Projection.FirstPerson(order.Tuning, order.Place);
            plate = strip.Orientation * ToGame(Projection.OnStrip(order.Tuning, order.Place));
        }
        var start = from ?? shoulder.Position;
        var tip = strip.Position + Vector3.Transform(Emitter.ToGame(Projection.On(stand, order.Tip)), plate);
        var wanted = PointingArm.Reach(ToPlain(start), ToPlain(tip), Axis(1, 0, 0), Axis(0, 1, 0), Axis(0, 0, 1));

        var back = Quaternion.Inverse(parent.Orientation);
        pose.SetRelative(bones[0], new RelativeTransform(Vector3.Transform(Vector3.Lerp(shoulder.Position, start, order.Reach) - parent.Position, back),
            back * Quaternion.Slerp(shoulder.Orientation, ToGame(wanted.Shoulder), order.Reach)));
        pose.SetRelativeOrientationSlerp(bones[1], ToGame(wanted.Elbow), order.Reach);
        pose.SetRelativeOrientationSlerp(bones[2], ToGame(wanted.Forearm), order.Reach);
        pose.SetRelativeOrientationSlerp(bones[3], ToGame(wanted.Wrist), order.Reach);
        for (int i = 0; i < PointingArm.Fingers.Length; i++)
            pose.SetRelativeOrientationSlerp(bones[4 + i], ToGame(PointingArm.Fingers[i].Turn), order.Reach);

        System.Numerics.Vector3 Axis(float x, float y, float z) => ToPlain(Vector3.Transform(new Vector3(x, y, z), plate));
    }

    private static System.Numerics.Vector3 ToPlain(Vector3 v) => new(v.X, v.Y, v.Z);
    private static System.Numerics.Quaternion ToPlain(Quaternion q) => new(q.X, q.Y, q.Z, q.W);
    private static Quaternion ToGame(System.Numerics.Quaternion q) => new(q.X, q.Y, q.Z, q.W);

    private static Quaternion Turn(float[] q) => Quaternion.Normalize(new Quaternion(q[0], q[1], q[2], q[3]));

    private static (int Scapula, int Shoulder, int Elbow, int Forearm, int Wrist)? Joints(IRiggedAnimator rig)
    {
        var s = rig.Skeleton;
        return s.TryGetBone("Shoulder_L") is { Parent: >= 0 } shoulder && s.TryGetBone("Elbow_L") is { } elbow && s.TryGetBone("ElbowPart1_L") is { } forearm && s.TryGetBone("Wrist_L") is { } wrist
            ? (shoulder.Parent, shoulder.Index, elbow.Index, forearm.Index, wrist.Index)
            : null;
    }
}

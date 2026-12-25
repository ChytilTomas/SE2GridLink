using Keen.Game2.Client.WorldObjects.Character;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.VRage.Animation.Client.Animator;
using Keen.VRage.Animation.Client.GameObjects;
using Keen.VRage.Core;
using Keen.VRage.Core.Render;
using Keen.VRage.Core.Render.Data;
using Keen.VRage.Core.Render.Materials;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.Contracts;
using Keen.VRage.Render.Data;
using Keen.VRage.Render.Data.VertexFormat;
using Keen.VRage.Render.EngineComponents;
using Keen.VRage.Render.Utils;
using SE2Core;

namespace SE2GridLink.Game;

/// <summary>
/// The strip beside the display on the engineer's left forearm. Its model comes from the small mod in mod\GridLink, which run-game.ps1 loads
/// with the plugin; without that mod it is the plain shape of Strip in the game's own materials. Only drawn, so never in a save. Client thread only.
///
/// It hangs on the character's render root, like the body, and follows the bone the sleeve moves with. The renderer does not allow the
/// character to go while the strip still hangs on it, so Hooks calls Remove just before.
/// </summary>
internal static class Emitter
{
    private const string Bone = "ElbowPart1_L", LightPart = "GridLinkLight";
    // Made by art\emitter_export.py. The model lies half turned about the strip's long axis x, as assets do.
    private static readonly Guid Model = new("bc45408e-28bd-5f75-8b03-faa81669dee3"), ModelLightOff = new("e1656c3f-e909-54cc-ba23-67564912ef74");
    private static readonly (string Part, Guid On)[] ModelLights =
        [(LightPart, new Guid("8dc508c7-48c6-5727-9662-9b3cb6107757")), ("GridLinkLightCore", new Guid("a2463475-716e-57c3-87a0-686e7110e8d0"))];
    private static readonly System.Numerics.Matrix4x4 ModelTurn = System.Numerics.Matrix4x4.CreateRotationX(MathF.PI);

    // The plain shape
    private static readonly Guid LightOn = new("8ffced10-c911-4a5a-921f-075ee31ca2cc"), LightOff = new("d2648963-ef2b-442d-af7b-ee3d79dad677");
    private static readonly (Strip.Surface Surface, string Part, Guid Material)[] Parts =
    [
        (Strip.Surface.Body, "GridLinkBody", new Guid("cb933a73-bce4-4224-a7d8-c5083935dac8")),
        (Strip.Surface.Rim, "GridLinkRim", new Guid("0c3be477-8bff-4e2c-8a0e-d7d842905ae9")),
        (Strip.Surface.Light, LightPart, LightOff),
    ];
    private static readonly Dictionary<Guid, string> Suits = new()     // the suit's render model
    {
        [new Guid("877651a4-174f-42c3-98a9-a99a059efef8")] = nameof(WristTuning.Default),
        [new Guid("c3498d13-2c4d-467b-86d9-5fc814c68cf4")] = nameof(WristTuning.Pioneer),
        [new Guid("b0796f6d-ca42-45ad-8cba-e7644083ce10")] = nameof(WristTuning.Veteran),
        [new Guid("678c3920-aa9a-42eb-a8ea-c4ed7d0f4ca4")] = nameof(WristTuning.Veteran),
    };

    private sealed class Worn(Entity wearer, RiggingAnimatorProviderComponent animator, RuntimeModel? plain, ModelEntity model)
    {
        public readonly Entity Wearer = wearer;
        public readonly RiggingAnimatorProviderComponent Animator = animator;
        public readonly RuntimeModel? Plain = plain;       // null: the model of the mod
        public readonly ModelEntity Model = model;
        public CharacterPerspectiveType? Perspective;
        public string? Suit;
        public bool Lit, Visible;
    }

    private static Worn? _worn;
    private static Entity? _refused;        // a character without the needed parts is reported once

    /// <summary>Puts the strip on the character if it is not there yet, and moves it with the arm. own: the player controls this character now.</summary>
    public static void Follow(Entity wearer, bool own, bool seated, bool alive, bool lit, WristTuning tuning)
    {
        if (_worn != null && !ReferenceEquals(_worn.Wearer, wearer))
            Remove();
        if (_worn == null && !PutOn(wearer))
            return;
        var worn = _worn!;
        var animator = (IRiggedAnimator)worn.Animator;
        bool firstPerson = worn.Animator.RiggedAnimatorOverride != null;
        if (animator.Skeleton.TryGetBone(Bone) is not { } bone)
            return;

        string suit = SuitOf(wearer);
        if (suit != worn.Suit)
        {
            worn.Suit = suit;
            Log.Write($"EMITTER suit: {suit}");
        }
        RelativeTransform arm = animator.GetPose().GetAbsolute(bone.Index), onArm = ToGame((worn.Plain == null ? ModelTurn : System.Numerics.Matrix4x4.Identity) * Strip.OnBone(PlaceOn(wearer, tuning)));
        worn.Model.UpdateTransform(arm * onArm);

        // The game squeezes the depth of everything that belongs to the first-person arms, so the strip must be marked as they are.
        var perspective = firstPerson ? CharacterPerspectiveType.FirstPerson : own ? CharacterPerspectiveType.ThirdPerson : CharacterPerspectiveType.None;
        if (perspective != worn.Perspective)
        {
            CharacterPerspectiveHelper.SetEntityCharacterPerspectiveType(worn.Model, perspective);
            Log.Write($"EMITTER view: {perspective}");
            worn.Perspective = perspective;
        }
        if (lit != worn.Lit)
        {
            Light(worn, lit);
            worn.Lit = lit;
        }
        bool visible = firstPerson ? alive : !seated;     // the game hides the first-person arms at death, and in a seat perhaps the body
        if (visible != worn.Visible)
        {
            worn.Model.SetRenderFlagsState(RenderFlags.Visible, visible);
            worn.Visible = visible;
        }
    }

    /// <summary>For the hologram: what the strip hangs on, where the strip is (its own axes, see Strip), then in first person the shoulder of the arms, else the eyes.</summary>
    public static (RootEntity Root, RelativeTransform Strip, RelativeTransform? Shoulder, Vector3? Eyes)? Place(Entity wearer, WristTuning tuning)
    {
        if (_worn is not { Visible: true } worn || !ReferenceEquals(worn.Wearer, wearer) || wearer.AsInterface<IRenderParent>()?.RenderRootEntity is not { IsValid: true } root)
            return null;
        var skeleton = ((IRiggedAnimator)worn.Animator).Skeleton;
        if (skeleton.TryGetBone(Bone) is not { } bone || skeleton.TryGetBone("Shoulder_L") is not { } shoulder)
            return null;
        var pose = ((IRiggedAnimator)worn.Animator).GetPose();
        var strip = pose.GetAbsolute(bone.Index) * ToGame(Strip.OnBone(PlaceOn(wearer, tuning)));
        if (worn.Perspective == CharacterPerspectiveType.FirstPerson)
            return (root, strip, pose.GetAbsolute(shoulder.Index), null);
        return (root, strip, null, Eyes((IRiggedAnimator)worn.Animator));
    }

    public static bool ThirdPerson => _worn?.Perspective == CharacterPerspectiveType.ThirdPerson;

    /// <summary>The middle between the eyes, in the axes of the character's root.</summary>
    public static Vector3? Eyes(IRiggedAnimator rig) => rig.Skeleton.TryGetBone("Eye_L") is { } left && rig.Skeleton.TryGetBone("Eye_R") is { } right
        ? (rig.GetPose().GetAbsolute(left.Index).Translation + rig.GetPose().GetAbsolute(right.Index).Translation) / 2 : null;

    public static void Remove()
    {
        if (_worn is not { } worn)
            return;
        _worn = null;
        worn.Model.Dispose();       // before the mesh that it shows
        worn.Plain?.Dispose();
        Log.Write("EMITTER off");
    }

    private static bool PutOn(Entity wearer)
    {
        if (ReferenceEquals(_refused, wearer))
            return false;
        var animator = wearer.TryGet(FirstPersonModeRenderCharacterAdapterComponent.SWITCHING_RIGGING_ANIMATOR_TAG) as RiggingAnimatorProviderComponent;
        var root = wearer.AsInterface<IRenderParent>()?.RenderRootEntity;
        if (animator == null || root is not { IsValid: true } || ((IRiggedAnimator)animator).Skeleton.TryGetBone(Bone) == null)
        {
            _refused = wearer;
            Log.Write($"EMITTER not possible: animator {(animator == null ? "missing" : "found")}, render root {(root is { IsValid: true } ? "found" : "missing")}, bone {Bone} needed");
            return false;
        }
        var render = RenderEngineComponent.Instance.RenderContracts;
        var plain = Material(ModelLightOff) == null ? render.CreateRuntimeModel(ToGame(Strip.Build()), RenderRuntimeDataType.Unknown) : (RuntimeModel?)null;
        var model = render.CreateModelEntity("GridLink emitter", plain ?? new ResourceHandle(Model), RelativeTransform.Identity, root, RenderFlags.ForceHighestLOD);     // shown once it has its place
        _worn = new Worn(wearer, animator, plain, model);
        Light(_worn, false);        // the model's own lights are on
        Log.Write(plain == null ? "EMITTER on" : "EMITTER on, plain shape: the mod GridLink is not loaded");
        return true;
    }

    private static void Light(Worn worn, bool on)
    {
        if (worn.Plain != null)
            Set(LightPart, on ? LightOn : LightOff);
        else
            foreach (var (part, lit) in ModelLights)
                Set(part, on ? lit : ModelLightOff);

        void Set(string part, Guid id)
        {
            if (Material(id) is { } material)
                worn.Model.SetMaterial(StringId.Get(part), material);
        }
    }

    public static StripPlace PlaceOn(Entity wearer, WristTuning tuning) => SuitOf(wearer) switch
    {
        nameof(WristTuning.Pioneer) => tuning.Pioneer,
        nameof(WristTuning.Veteran) => tuning.Veteran,
        _ => tuning.Default,
    };

    private static string SuitOf(Entity wearer)
    {
        foreach (var body in wearer.Components.OfType<CharacterRenderStrategyComponent>())
            if (body.ModelDefinition is { } model && Suits.TryGetValue(model.Guid, out var suit))
                return suit;
        return "unknown";
    }

    private static MaterialDefinition? Material(Guid id) =>
        Singleton<DefinitionManager>.Instance.TryGetDefinition<MaterialDefinition>(id, out var material) ? material : null;

    private static RuntimeMeshData<VertexFormatPositionUV0Packed, VertexFormatNormalTangentPacked, VertexFormatNull> ToGame(Strip.Mesh strip)
    {
        var mesh = new RuntimeMeshData<VertexFormatPositionUV0Packed, VertexFormatNormalTangentPacked, VertexFormatNull>("GridLink emitter", strip.Vertices.Length, strip.Indices.Length);
        var box = BoundingBox.CreateInvalid();
        foreach (var v in strip.Vertices)
        {
            mesh.VertexStream0.Add(new VertexFormatPositionUV0Packed(ToGame(v.Position), new Vector2(v.Uv.X, v.Uv.Y)));
            mesh.VertexStream1.Add(new VertexFormatNormalTangentPacked(ToGame(v.Normal), new Vector4(ToGame(v.Tangent), 1)));
            box.Include(ToGame(v.Position));
        }
        foreach (int i in strip.Indices)
            mesh.Indices.Add(i);
        foreach (var (surface, start, count) in strip.Parts)
        {
            var (_, part, material) = Parts.First(p => p.Surface == surface);
            mesh.SubParts.Add(new IRuntimeMeshData.SubPart { Name = part, IndexStart = start, IndicesCount = count, Material = Material(material) ?? throw new InvalidOperationException($"material {material} is not in this game") });
        }
        mesh.AABB = box;
        return mesh;
    }

    public static Vector3 ToGame(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    public static RelativeTransform ToGame(System.Numerics.Matrix4x4 m)
    {
        var q = System.Numerics.Quaternion.CreateFromRotationMatrix(m);
        return new RelativeTransform(ToGame(m.Translation), new Quaternion(q.X, q.Y, q.Z, q.W));
    }
}

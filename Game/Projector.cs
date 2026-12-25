using System.Collections.Immutable;
using System.Reflection;
using Keen.VRage.Core;
using Keen.VRage.Core.Render;
using Keen.VRage.Core.Render.Data;
using Keen.VRage.Core.Render.Materials;
using Keen.VRage.Core.Render.Materials.Templates;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.Contracts;
using Keen.VRage.Render.Data;
using Keen.VRage.Render.Data.VertexFormat;
using Keen.VRage.Render.EngineComponents;
using Keen.VRage.Render.OutputContracts;
using SE2Core;

namespace SE2GridLink.Game;

/// <summary>
/// Draws the hologram over the strip: a live picture of the list, as the game's LCDs have one, on a see-through plate, and the light from the emitter to it.
/// Only drawn, so never in a save. Client thread only.
///
/// Plate and light use the material of the game's voxel hand: unlit, see-through, smoothed with the rest of the picture, and with a size
/// and a colour of its own for each entity. Text and shapes write no transparency into a picture, so the plate has one opacity everywhere.
/// </summary>
internal static class Projector
{
    private const int Pixels = 7;       // per mm of the layout
    private static readonly Guid State = new("e4981e31-5217-4f14-9d74-67b068f1faeb");               // VoxelHandUV
    private static readonly Guid LightMaterial = new("957c7c7f-614b-5eef-baf2-e96ea0128faa");      // art\beam_export.py; without the mod there is no light
    private static readonly Guid Bold = new("5ab8a193-b032-4c0d-9338-e9273f1e3af8"), Regular = new("984b5200-190a-456a-bcf0-5c1c7afe0028");     // Noto Sans
    private const double RedrawSeconds = 1;

    private sealed class Shown(OffscreenRenderTarget picture, Drawn plate, Drawn? light, WristTuning tuning, StripPlace place, bool level)
    {
        public readonly OffscreenRenderTarget Picture = picture;
        public readonly Drawn Plate = plate;
        public readonly Drawn? Light = light;
        public WristTuning Tuning = tuning;
        public readonly StripPlace Place = place;
        public readonly System.Numerics.Quaternion OnStrip = Projection.OnStrip(tuning, place);
        public readonly bool Level = level;         // third person: faces the eyes instead of being fixed to the strip
        public string? Key;         // of the view on the picture
        public long DrawnAt;
        public int Part = -1;
        public float Way;           // 0 folded, 1 open
        public bool Visible;
        public Vector3? Eye;        // from the character's root; only known while the arm is all the way up
    }

    /// <summary>A mesh with its material, and what shows parts of it: one entity for the plate, one for each sheet of the light.</summary>
    private sealed class Drawn(Glow glow)
    {
        public readonly Glow Glow = glow;
        public bool Added;
        public RuntimeModel? Mesh;
        public readonly List<ModelEntity> Bodies = [];
    }

    /// <summary>One of our materials, whose strength follows the game's exposure.</summary>
    private sealed class Glow(VoxelHandMaterialDefinition material, VoxelHandMaterialDefinitionObjectBuilder source)
    {
        public readonly VoxelHandMaterialDefinition Material = material;
        public readonly VoxelHandMaterialDefinitionObjectBuilder Source = source;
    }

    private static MethodBase? _addMaterial, _reuploadMaterial, _removeMaterial;
    private static Shown? _shown;
    private static readonly Queue<(long Since, VoxelHandMaterialDefinition[] Materials)> Leaving = [];
    private static bool _listening;
    private static float _exposure;         // written by the renderer's report

    /// <summary>The list can be seen on the hologram now.</summary>
    public static bool On => _shown is { Way: > 0 };

    public static void Declare(Feature f)
    {
        _addMaterial = f.NeedMethod(typeof(MaterialSystem), "AddRuntimeMaterial");
        _reuploadMaterial = f.NeedMethod(typeof(MaterialSystem), "ReuploadMaterial");
        _removeMaterial = f.NeedMethod(typeof(MaterialSystem), "RemoveMaterial");
    }

    /// <summary>strip: where the emitter is now. shoulder: of the first-person arms, null in third person. eyes: the other way round. up: the arm has arrived.</summary>
    private static float _way;       // how far it was unfolded, while it is made anew
    private static int _waited;

    public static void Follow(RootEntity root, RelativeTransform strip, RelativeTransform? shoulder, Vector3? eyes, System.Numerics.Quaternion sway, bool wanted, bool up, StripPlace place, WristTuning tuning, PillView view, float seconds)
    {
        if (_shown is { } lit && lit.Tuning != tuning && lit.Tuning with { HologramBrightness = tuning.HologramBrightness, HologramBeam = tuning.HologramBeam, PointerSpeed = tuning.PointerSpeed, SoundVolume = tuning.SoundVolume } == tuning)
        {
            lit.Tuning = tuning;        // only the light: nothing has to be made anew
            Shine(lit, force: true);
        }
        if (_shown != null && (_shown.Tuning != tuning || _shown.Place != place || _shown.Level != eyes.HasValue))
        {
            _way = _shown.Way;       // another view or another setting does not fold it
            bool turned = _shown.Level != eyes.HasValue;
            Remove();
            if (!turned)
                _waited = 3;        // the head has long been turned
        }
        if (_shown == null && !(wanted && up))
        {
            _way = _waited = 0;
            return;
        }
        if (_shown == null && eyes.HasValue && _waited++ < 3)       // the head turns first: the mesh keeps the shape for where the eyes are now
            return;
        var stand = eyes is { } e ? Projection.Face(tuning, ToPlain(strip.Position), ToPlain(strip.Orientation), ToPlain(e)) : Projection.FirstPerson(tuning, place);
        if (_shown == null)
        {
            _shown = Create(root, tuning, place, stand, eyes.HasValue);
            _shown.Way = _way;
            _way = _waited = 0;
        }
        var shown = _shown;
        if (shoulder is { } s && up)
        {
            var camera = s.Orientation * Quaternion.Inverse(ToGame(sway) * new Quaternion(tuning.ShoulderTurn[0], tuning.ShoulderTurn[1], tuning.ShoulderTurn[2], tuning.ShoulderTurn[3]));
            shown.Eye = s.Position - Vector3.Transform(new Vector3(tuning.Shoulder[0], tuning.Shoulder[1], tuning.Shoulder[2]), camera);
        }
        shown.Way = Math.Clamp(shown.Way + (wanted && up ? seconds / Beam.UnfoldSeconds : -seconds / Beam.FoldSeconds), 0, 1);
        if (shown.Way > 0)
        {
            if (shown.Key != view.Key || System.Diagnostics.Stopwatch.GetElapsedTime(shown.DrawnAt).TotalSeconds > RedrawSeconds)       // again, because fonts and shaders may have come late
                Draw(shown, view);
            var (light, open) = Beam.Opening(shown.Way);
            float size = 1;
            var at = strip.Position;
            if (shoulder != null && shown.Eye is { } eye)
            {
                float nearer = Projection.Nearer(tuning);
                at = eye + (at - eye) * nearer;
                size = nearer;
            }
            // Both grow out of the emitter, which is the origin of their meshes.
            var turn = shown.Level ? ToGame(stand.Turn) : strip.Orientation * ToGame(shown.OnStrip);
            Place(shown.Plate.Bodies[0], turn, size * (.9f + .1f * open), 1, Projection.Opacity(tuning, Volatile.Read(ref _exposure)) * open);
            for (int i = 0; i < shown.Light?.Bodies.Count; i++)
            {
                var (angle, strong) = Beam.Sheet(i, Environment.TickCount64 / 1000d);
                Place(shown.Light.Bodies[i], turn * Quaternion.CreateFromAxisAngle(new Vector3(0, 0, 1), angle), size * (.25f + .75f * light), light * strong, Beam.Opacity);
            }

            void Place(ModelEntity body, Quaternion facing, float scale, float bright, float opacity)
            {
                body.UpdateTransform(new RelativeTransform(at, facing));
                body.SetEntityCustomData(new VoxelHandMeshData(new Vector3(scale), new ColorSRGB(bright, bright, bright, opacity), new ColorSRGB(1f, 1f, 1f, 1f)));
            }
            Shine(shown, force: false);
        }
        if (shown.Way > 0 != shown.Visible)
        {
            shown.Visible = !shown.Visible;
            foreach (var body in shown.Light == null ? shown.Plate.Bodies : [.. shown.Plate.Bodies, .. shown.Light.Bodies])
                body.SetRenderFlagsState(RenderFlags.Visible, shown.Visible);
            Log.Write(shown.Visible ? FormattableString.Invariant($"HOLOGRAM on: {(shoulder == null ? $"third person, {(eyes == null ? "eyes not found, fixed to the strip" : "facing the eyes")}" : $"first person, nearer {Projection.Nearer(tuning):F3}")}, exposure {_exposure:F2}, strength {shown.Plate.Glow.Source.AmbientStrength:G3}") : "HOLOGRAM off");
        }
    }

    /// <summary>Must come before the character goes: the hologram hangs on it.</summary>
    public static void Remove()
    {
        if (_shown is not { } shown)
            return;
        _shown = null;
        Clear(shown.Picture, shown.Plate, shown.Light);
        Log.Write("HOLOGRAM removed");
    }

    /// <summary>The entity first, before what it shows, and also when a later step fails: the game does not let a character go while something hangs on it.</summary>
    private static void Clear(OffscreenRenderTarget picture, params Drawn?[] all)
    {
        foreach (var drawn in all)
            foreach (var body in drawn?.Bodies ?? [])
                Try(() => body.Dispose());
        foreach (var drawn in all)
            Try(() => drawn?.Mesh?.Dispose());
        Try(picture.Dispose);       // at once: the game may be closing, and it reports a picture that is left, but not a material
        Leaving.Enqueue((System.Diagnostics.Stopwatch.GetTimestamp(), [.. all.Where(d => d is { Added: true }).Select(d => d!.Glow.Material)]));
    }

    /// <summary>
    /// Main thread, once a second, also without a world. The renderer takes an entity out of its scene only after it has carried out all orders of the
    /// frame: a material removed in the same frame is still in use, which the game reports as a fault, with an error report when it closes.
    /// </summary>
    public static void Release()
    {
        if (Singleton<VRageCore>.Instance.ExitToken.IsCancellationRequested)
            return;     // the renderer takes no more orders while it closes, and frees the materials itself
        while (Leaving.TryPeek(out var old) && System.Diagnostics.Stopwatch.GetElapsedTime(old.Since).TotalSeconds > .5)
        {
            Leaving.Dequeue();
            foreach (var material in old.Materials)
                Try(() => _removeMaterial!.Invoke(RenderEngineComponent.Instance.RenderContracts.GetMaterialSystem(), [material]));
        }
    }

    private static void Try(Action release)     // one that fails must not keep the others
    {
        try
        {
            release();
        }
        catch (Exception ex)
        {
            Log.Write($"HOLOGRAM part not released: {ex}");
        }
    }

    private static Shown Create(RootEntity root, WristTuning tuning, StripPlace place, Projection.Stand stand, bool level)
    {
        var engine = RenderEngineComponent.Instance;
        if (!_listening)
        {
            _listening = true;
            engine.RenderOutputManager.OnExposureChanged += e => Volatile.Write(ref _exposure, e.ActualExposure);
        }
        var state = Definition<MaterialStateDefinition>(State) ?? throw new InvalidOperationException("the game's see-through material is missing");
        var render = engine.RenderContracts;
        var picture = render.CreateOffscreenTarget("GridLink hologram", new Vector2I((int)Pill.Width * Pixels, (int)Pill.Height * Pixels));
        Drawn? plate = null, light = null;
        try
        {
            plate = new Drawn(NewGlow(state, picture.TextureHandle, null));
            Make(plate, "GridLink hologram", ToGame(Projection.Build(stand), plate.Glow.Material), 1);
            if (Definition<VoxelHandMaterialDefinition>(LightMaterial) is { } own)
            {
                light = new Drawn(NewGlow(state, own.Texture, own.ExtTexture));
                Make(light, "GridLink light", ToGame(Projection.BuildLight(stand), light.Glow.Material), Beam.Sheets);
                for (int i = 0; i < Beam.Sheets; i++)
                    light.Bodies[i].SetVisibleParts([StringId.Get(PartName(i))]);
            }
            var shown = new Shown(picture, plate, light, tuning, place, level);
            Shine(shown, force: true);
            Log.Write($"HOLOGRAM made{(light == null ? ", without the light: the mod GridLink is not loaded" : "")}");
            return shown;
        }
        catch
        {
            Clear(picture, plate, light);
            throw;
        }

        void Make(Drawn drawn, string name, RuntimeMeshData<VertexFormatPositionUV0Packed, VertexFormatNormalTangentPacked, VertexFormatNull> shape, int bodies)
        {
            _addMaterial!.Invoke(render.GetMaterialSystem(), [drawn.Glow.Material]);
            drawn.Added = true;
            var mesh = render.CreateRuntimeModel(shape, RenderRuntimeDataType.Unknown);
            drawn.Mesh = mesh;
            for (int i = 0; i < bodies; i++)
                drawn.Bodies.Add(render.CreateModelEntity(name, mesh, RelativeTransform.Identity, root, RenderFlags.ForceHighestLOD));     // shown once it has its place
        }
    }

    private static Glow NewGlow(MaterialStateDefinition state, ResourceHandle<TextureAsset> colour, ResourceHandle<TextureAsset>? opacity)
    {
        var source = DefinitionHelper.CreateObjectBuilder<VoxelHandMaterialDefinitionObjectBuilder>();
        source.DefaultState = state;
        source.Texture = colour;
        source.ExtTexture = opacity;
        source.LightDir = new Vector3(0, 0, 1);
        source.AmbientStrength = 1;         // the rest is off: no light, no highlight where it meets other things
        source.TextureSize = 1;
        source.BackfaceBrightness = 1;
        return new Glow(RuntimeDefinitionHelper.Create<VoxelHandMaterialDefinition>(source, null, keepBuilderGuid: true), source);
    }

    /// <summary>Keeps the hologram equally bright on screen while the game's eye gets used to light and dark.</summary>
    private static void Shine(Shown shown, bool force)
    {
        float exposure = Volatile.Read(ref _exposure), strength = Projection.Strength(shown.Tuning.HologramBrightness, exposure, Projection.Opacity(shown.Tuning, exposure));
        if (!force && Math.Abs(strength / shown.Plate.Glow.Source.AmbientStrength - 1) < 0.02f)
            return;
        var materials = RenderEngineComponent.Instance.RenderContracts.GetMaterialSystem();
        Set(shown.Plate.Glow, strength);
        if (shown.Light != null)
            Set(shown.Light.Glow, Projection.Strength(shown.Tuning.HologramBeam, exposure, Beam.Opacity));

        void Set(Glow glow, float value)
        {
            glow.Source.AmbientStrength = value;
            glow.Material.Init(glow.Source);
            _reuploadMaterial!.Invoke(materials, [glow.Material]);
        }
    }

    /// <summary>Runs the drawing of the upper line, so that a fault there leaves the rest of the hologram alone.</summary>
    public static Action<Action>? AboutGrid { get; set; }

    private static void Draw(Shown shown, PillView view)
    {
        shown.Key = view.Key;
        shown.DrawnAt = System.Diagnostics.Stopwatch.GetTimestamp();
        var ui = RenderEngineComponent.Instance.RenderContracts.GetUISystem();
        using (var batch = ui.CreateImmediateBatchFor(shown.Picture, 0, "GridLink hologram"))
            Pill.Draw(new Pane(batch, ui.GetFont(new ResourceHandle<FontAsset>(Bold)), ui.GetFont(new ResourceHandle<FontAsset>(Regular))), view, AboutGrid);
        if (view.Plate == shown.Part)
            return;
        shown.Part = view.Plate;
        shown.Plate.Bodies[0].SetVisibleParts([StringId.Get(PartName(shown.Part))]);
    }

    private static string PartName(int part) => $"GridLink{part}";

    private sealed class Pane(IDrawBatch batch, Font bold, Font regular) : IPane
    {
        private const float Capitals = 0.714f;      // height of a capital letter of Noto Sans

        public void Fill(float x, float y, float width, float height, float radius, Ink ink) =>
            batch.DrawFill(Outline(x, y, width, height, radius), Colour(ink), null, ignoreBounds: true);

        public void Frame(float x, float y, float width, float height, float radius, float line, Ink ink) =>
            batch.DrawPath(Outline(x, y, width, height, radius), Colour(ink), line * Pixels, ignoreBounds: true);

        /// <summary>The same way round as <see cref="Outline"/>.</summary>
        public void Area(System.Numerics.Vector2[] corners, Ink ink)
        {
            float turn = 0;
            for (int i = 0; i < corners.Length; i++)
            {
                var (a, b) = (corners[i], corners[(i + 1) % corners.Length]);
                turn += a.X * b.Y - b.X * a.Y;
            }
            var way = turn > 0 ? Enumerable.Reverse(corners).ToArray() : corners;
            batch.DrawFill([.. way.Select((a, i) => (A: a, B: way[(i + 1) % way.Length])).Select(l => new QuadraticBezier2(new Vector2(l.A.X, l.A.Y) * Pixels, new Vector2(l.B.X, l.B.Y) * Pixels))],
                Colour(ink), null, ignoreBounds: true);
        }

        public void Line(System.Numerics.Vector2[] points, float width, Ink ink) =>
            batch.DrawPath(points.Zip(points.Skip(1), (a, b) => new QuadraticBezier2(new Vector2(a.X, a.Y) * Pixels, new Vector2(b.X, b.Y) * Pixels)).ToArray(), Colour(ink), width * Pixels, ignoreBounds: true);

        public void Text(float x, float y, float size, bool isBold, string text, Ink ink)
        {
            var font = isBold ? bold : regular;
            batch.DrawSubstring(font, new Vector2(x, y - (font.Ascent - Capitals / 2) * size) * Pixels, Colour(ink), text, size * Pixels / font.EmSizePx, ignoreBounds: true);
        }

        public float Width(string text, float size, bool isBold)
        {
            var font = isBold ? bold : regular;
            return font.MeasureString(text).X * size / font.EmSizePx;
        }

        private static ColorSRGB Colour(Ink ink) => new(ink.R, ink.G, ink.B, (byte)MathF.Round(ink.A * 255));

        /// <summary>Down the left side first, like the game's own rectangles.</summary>
        private static QuadraticBezier2[] Outline(float x, float y, float width, float height, float radius)
        {
            float left = x * Pixels, top = y * Pixels, right = left + width * Pixels, bottom = top + height * Pixels, r = Math.Min(radius * Pixels, Math.Min(right - left, bottom - top) / 2);
            var points = new List<(Vector2 To, Vector2? Bend)>();
            if (r <= 0)
                points.AddRange([(new(left, bottom), null), (new(right, bottom), null), (new(right, top), null), (new(left, top), null)]);
            else
            {
                Corner(left + r, bottom - r, 180);
                Corner(right - r, bottom - r, 90);
                Corner(right - r, top + r, 0);
                Corner(left + r, top + r, -90);
            }
            var line = new QuadraticBezier2[points.Count];
            for (int i = 0; i < line.Length; i++)
            {
                var from = points[(i + line.Length - 1) % line.Length].To;
                line[i] = points[i].Bend is { } bend ? new QuadraticBezier2(from, points[i].To, bend) : new QuadraticBezier2(from, points[i].To);
            }
            return [.. line.Where(l => l.From != l.To)];

            void Corner(float cx, float cy, float degrees)      // a quarter in two curves; the angle falls, y points down
            {
                points.Add((At(degrees, r), null));
                for (int i = 0; i < 2; i++)
                    points.Add((At(degrees - 45 * (i + 1), r), At(degrees - 45 * i - 22.5f, r / MathF.Cos(MathF.PI / 8))));

                Vector2 At(float angle, float far) => new(cx + MathF.Cos(angle * MathF.PI / 180) * far, cy + MathF.Sin(angle * MathF.PI / 180) * far);
            }
        }
    }

    private static T? Definition<T>(Guid id) where T : Definition =>
        Singleton<DefinitionManager>.Instance.TryGetDefinition<T>(id, out var found) ? found : null;

    private static RuntimeMeshData<VertexFormatPositionUV0Packed, VertexFormatNormalTangentPacked, VertexFormatNull> ToGame(Projection.Mesh source, MaterialDefinition material)
    {
        var mesh = new RuntimeMeshData<VertexFormatPositionUV0Packed, VertexFormatNormalTangentPacked, VertexFormatNull>("GridLink hologram", source.Vertices.Length, source.Indices.Length);
        var box = BoundingBox.CreateInvalid();
        box.Include(Vector3.Zero);          // the shader makes the mesh smaller towards this point
        foreach (var v in source.Vertices)
        {
            var at = new Vector3(v.Position.X, v.Position.Y, v.Position.Z);
            mesh.VertexStream0.Add(new VertexFormatPositionUV0Packed(at, new Vector2(v.Uv.X, v.Uv.Y)));
            mesh.VertexStream1.Add(new VertexFormatNormalTangentPacked(new Vector3(0, 0, 1), new Vector4(1, 0, 0, 1)));
            box.Include(at);
        }
        foreach (int i in source.Indices)
            mesh.Indices.Add(i);
        for (int i = 0; i < source.Parts.Length; i++)
            mesh.SubParts.Add(new IRuntimeMeshData.SubPart { Name = PartName(i), IndexStart = source.Parts[i].Start, IndicesCount = source.Parts[i].Count, Material = material });
        mesh.AABB = box;
        return mesh;
    }

    private static System.Numerics.Vector3 ToPlain(Vector3 v) => new(v.X, v.Y, v.Z);
    private static System.Numerics.Quaternion ToPlain(Quaternion q) => new(q.X, q.Y, q.Z, q.W);
    private static Quaternion ToGame(System.Numerics.Quaternion q) => new(q.X, q.Y, q.Z, q.W);
}

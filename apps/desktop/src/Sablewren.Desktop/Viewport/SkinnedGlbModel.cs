using System.IO;
using System.Numerics;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using SharpGLTF.Runtime;
using SharpGLTF.Schema2;
using SharpGLTF.Transforms;
using WpfMesh = System.Windows.Media.Media3D.MeshGeometry3D;
using WpfMaterial = System.Windows.Media.Media3D.Material;

namespace Sablewren.Desktop.Viewport;

/// <summary>
/// CPU-skinned playback of the Blender-baked <c>preview.glb</c> (all actors and props, one
/// scene-wide animation). glTF axes equal the canonical axes (Y-up, +Z forward), so meshes
/// are drawn without conversion. Vertex data is read once; each frame only re-skins
/// positions and normals.
/// </summary>
public sealed class SkinnedGlbModel
{
    /// <summary>One glTF primitive. Joints/Weights hold 4 influences per vertex (JOINTS_0/WEIGHTS_0).</summary>
    private sealed record Part(
        Vector3[] Positions, Vector3[] Normals, SparseWeight8[] Weights,
        int[] Joints, float[] JointWeights,
        Int32Collection Indices, PointCollection? TexCoords, WpfMaterial Material,
        int DrawableIndex);

    private static readonly Vector3[] NoMorphs = [];

    private readonly SceneInstance instance;
    private readonly List<Part> parts = [];
    private readonly DrawableInstance[] drawables;
    private readonly int track;

    public Model3DGroup Root { get; } = new();
    public double Duration { get; }

    /// <summary>Per-actor mapping from canonical meters to preview.glb space (bake_report.json).</summary>
    public IReadOnlyDictionary<string, CanonicalMapping> Mappings { get; }

    private SkinnedGlbModel(ModelRoot model, IReadOnlyDictionary<string, CanonicalMapping> mappings)
    {
        Mappings = mappings;
        var template = SceneTemplate.Create(model.DefaultScene);
        instance = template.CreateInstance();
        drawables = instance.ToArray();
        track = instance.Armature.AnimationTracks.Count > 0 ? 0 : -1;
        Duration = track >= 0 ? instance.Armature.AnimationTracks[track].Duration : 0;

        var materials = new Dictionary<int, WpfMaterial>();
        for (var d = 0; d < drawables.Length; d++)
        {
            var mesh = model.LogicalMeshes[drawables[d].Template.LogicalMeshIndex];
            foreach (var prim in mesh.Primitives)
            {
                var pos = prim.GetVertexAccessor("POSITION")?.AsVector3Array();
                if (pos is null) continue;
                var nrm = prim.GetVertexAccessor("NORMAL")?.AsVector3Array();
                var j0 = prim.GetVertexAccessor("JOINTS_0")?.AsVector4Array();
                var w0 = prim.GetVertexAccessor("WEIGHTS_0")?.AsVector4Array();
                var uv = prim.GetVertexAccessor("TEXCOORD_0")?.AsVector2Array();

                var weights = new SparseWeight8[pos.Count];
                var joints = new int[pos.Count * 4];
                var jointWeights = new float[pos.Count * 4];
                if (j0 is not null && w0 is not null)
                    for (var i = 0; i < pos.Count; i++)
                    {
                        weights[i] = SparseWeight8.Create(j0[i], w0[i]);
                        var (j, w) = (j0[i], w0[i]);
                        joints[i * 4] = (int)j.X; joints[i * 4 + 1] = (int)j.Y;
                        joints[i * 4 + 2] = (int)j.Z; joints[i * 4 + 3] = (int)j.W;
                        jointWeights[i * 4] = w.X; jointWeights[i * 4 + 1] = w.Y;
                        jointWeights[i * 4 + 2] = w.Z; jointWeights[i * 4 + 3] = w.W;
                    }

                var indices = new Int32Collection();
                foreach (var (a, b, c) in prim.GetTriangleIndices())
                {
                    indices.Add(a); indices.Add(b); indices.Add(c);
                }
                indices.Freeze();

                PointCollection? texCoords = null;
                if (uv is not null)
                {
                    texCoords = new PointCollection(uv.Count);
                    foreach (var t in uv) texCoords.Add(new System.Windows.Point(t.X, t.Y));
                    texCoords.Freeze();
                }

                var key = prim.Material?.LogicalIndex ?? -1;
                if (!materials.TryGetValue(key, out var material))
                    materials[key] = material = BuildMaterial(prim.Material);

                parts.Add(new Part(pos.ToArray(), nrm?.ToArray() ?? new Vector3[pos.Count],
                    weights, joints, jointWeights, indices, texCoords, material, d));
            }
        }
        ShowTime(0);
    }

    public static SkinnedGlbModel? TryLoad(string? glbPath)
    {
        if (string.IsNullOrEmpty(glbPath) || !File.Exists(glbPath)) return null;
        var model = ModelRoot.Load(glbPath);
        var report = Path.Combine(Path.GetDirectoryName(glbPath)!, "bake_report.json");
        return new SkinnedGlbModel(model, CanonicalMapping.ReadAll(report));
    }

    public void ShowTime(double seconds)
    {
        if (track >= 0)
            instance.Armature.SetAnimationFrame(track, (float)Math.Clamp(seconds, 0, Duration), false);

        // Enumerating the instance refreshes each drawable's transform from the armature.
        var current = instance.ToArray();
        var group = new Model3DGroup();
        foreach (var part in parts)
        {
            var transform = current[part.DrawableIndex].Transform;
            if (!transform.Visible) continue;
            var (positions, normals) = transform is SkinnedTransform skinned
                ? Skin(part, skinned.SkinMatrices.ToArray())
                : Rigid(part, transform);
            var mesh = new WpfMesh
            {
                Positions = new Point3DCollection(positions),
                Normals = new Vector3DCollection(normals),
                TriangleIndices = part.Indices,
                TextureCoordinates = part.TexCoords,
            };
            mesh.Freeze();
            group.Children.Add(new GeometryModel3D(mesh, part.Material) { BackMaterial = part.Material });
        }
        group.Freeze();
        Root.Children.Clear();
        Root.Children.Add(group);
    }

    /// <summary>Linear blend skinning, parallel over vertex chunks (~50k vertices per scene).</summary>
    private static (Point3D[], Vector3D[]) Skin(Part part, Matrix4x4[] joints)
    {
        var n = part.Positions.Length;
        var positions = new Point3D[n];
        var normals = new Vector3D[n];
        Parallel.For(0, (n + 2047) / 2048, chunk =>
        {
            var end = Math.Min(n, (chunk + 1) * 2048);
            for (var i = chunk * 2048; i < end; i++)
            {
                var m = default(Matrix4x4);
                for (var k = 0; k < 4; k++)
                {
                    var w = part.JointWeights[i * 4 + k];
                    if (w != 0) m += joints[part.Joints[i * 4 + k]] * w;
                }
                var p = Vector3.Transform(part.Positions[i], m);
                var nn = Vector3.TransformNormal(part.Normals[i], m);
                positions[i] = new Point3D(p.X, p.Y, p.Z);
                normals[i] = new Vector3D(nn.X, nn.Y, nn.Z);
            }
        });
        return (positions, normals);
    }

    private static (Point3D[], Vector3D[]) Rigid(Part part, IGeometryTransform transform)
    {
        var n = part.Positions.Length;
        var positions = new Point3D[n];
        var normals = new Vector3D[n];
        for (var i = 0; i < n; i++)
        {
            var p = transform.TransformPosition(part.Positions[i], NoMorphs, in part.Weights[i]);
            var nn = transform.TransformNormal(part.Normals[i], NoMorphs, in part.Weights[i]);
            positions[i] = new Point3D(p.X, p.Y, p.Z);
            normals[i] = new Vector3D(nn.X, nn.Y, nn.Z);
        }
        return (positions, normals);
    }

    private static WpfMaterial BuildMaterial(SharpGLTF.Schema2.Material? source)
    {
        Brush brush = new SolidColorBrush(Color.FromRgb(0x8C, 0x93, 0xA0));
        var channel = source?.FindChannel("BaseColor");
        if (channel is { } ch)
        {
            var image = ch.Texture?.PrimaryImage?.Content;
            if (image is { } content && !content.IsEmpty)
            {
                try
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = new MemoryStream(content.Content.ToArray());
                    bitmap.EndInit();
                    bitmap.Freeze();
                    brush = new ImageBrush(bitmap)
                    {
                        // UVs are absolute texture coordinates (0..1, top-left origin like glTF).
                        ViewportUnits = BrushMappingMode.Absolute,
                        Viewport = new System.Windows.Rect(0, 0, 1, 1),
                        TileMode = TileMode.Tile,
                    };
                }
                catch (NotSupportedException)
                {
                    // Unsupported image format: fall back to the base colour factor.
                }
            }
            if (brush is SolidColorBrush)
            {
                var c = ch.Color;
                brush = new SolidColorBrush(Color.FromScRgb(1f, c.X, c.Y, c.Z));
            }
        }
        brush.Freeze();
        var group = new MaterialGroup();
        group.Children.Add(new DiffuseMaterial(brush));
        group.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), 30));
        group.Freeze();
        return group;
    }
}

/// <summary>
/// Canonical point -> preview.glb point for one actor (from bake_report.json):
/// the hips travel with <see cref="TravelScale"/>, limbs keep the rig's <see cref="BodyScale"/>.
/// glTF space equals Blender space mapped by C^-1 (Blender x, y, z -> glTF x, z, -y).
/// </summary>
public sealed record CanonicalMapping(Vector3 Origin, Vector3 OffsetGltf, float TravelScale, float BodyScale)
{
    public Vector3[] Apply(Vector3[] canonical, int hipsIndex = 0)
    {
        var hips = canonical[hipsIndex];
        var hipsOut = OffsetGltf + (hips - Origin) * TravelScale;
        var result = new Vector3[canonical.Length];
        for (var i = 0; i < canonical.Length; i++)
            result[i] = hipsOut + (canonical[i] - hips) * BodyScale;
        return result;
    }

    public static IReadOnlyDictionary<string, CanonicalMapping> ReadAll(string reportPath)
    {
        var result = new Dictionary<string, CanonicalMapping>();
        if (!File.Exists(reportPath)) return result;
        using var doc = JsonDocument.Parse(File.ReadAllText(reportPath));
        if (!doc.RootElement.TryGetProperty("canonical_to_preview", out var map)) return result;
        foreach (var actor in map.EnumerateObject())
        {
            var o = Vec(actor.Value.GetProperty("origin"));
            var b = Vec(actor.Value.GetProperty("offset_blender"));
            result[actor.Name] = new CanonicalMapping(
                o, new Vector3(b.X, b.Z, -b.Y),
                actor.Value.GetProperty("scale").GetSingle(),
                actor.Value.GetProperty("body_scale").GetSingle());
        }
        return result;
    }

    private static Vector3 Vec(JsonElement e) =>
        new(e[0].GetSingle(), e[1].GetSingle(), e[2].GetSingle());
}

using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using HelixToolkit.Geometry;
using Sablewren.Core.Contracts;
using Sablewren.Core.Motion;
using Point3D = System.Windows.Media.Media3D.Point3D;
using Vector3D = System.Windows.Media.Media3D.Vector3D;
using WpfMesh = System.Windows.Media.Media3D.MeshGeometry3D;

namespace Sablewren.Desktop.Viewport;

/// <summary>
/// Motion preview for one or two actors. Draws each canonical skeleton (meters, Y-up,
/// +Z forward, +X subject-left; docs/conventions.md), held props, the floor and the root
/// paths, and, when the run has a Blender <c>preview.glb</c>, the skinned characters.
/// With a model loaded, skeletons are mapped into the model's space (bake_report.json) so
/// the overlay lines up with the meshes. Joints are coloured by solver status.
/// </summary>
public partial class SkeletonViewport : UserControl, IMotionPreview
{
    private const float BoneRadius = 0.018f;
    private const float JointRadius = 0.028f;
    private const float HeadRadius = 0.09f;
    private const float PropRadius = 0.015f;

    private static readonly Dictionary<string, Color> StatusColors = new()
    {
        ["observed"] = Color.FromRgb(0xE6, 0xE7, 0xEA),
        ["inferred"] = Color.FromRgb(0xE0, 0xA4, 0x4A),
        ["held"] = Color.FromRgb(0xE0, 0x7B, 0x39),
        ["missing"] = Color.FromRgb(0xE5, 0x53, 0x4B),
    };

    // Per-actor bone colours (right/centre, left side). Actor 2 is warm so pairs read apart.
    private static readonly (Color Bone, Color Left)[] ActorColors =
    [
        (Color.FromRgb(0x9A, 0xA3, 0xB2), Color.FromRgb(0x6F, 0xB3, 0xE8)),
        (Color.FromRgb(0xC2, 0xA8, 0x86), Color.FromRgb(0x7F, 0xD1, 0xA8)),
    ];

    private static readonly Color PropColor = Color.FromRgb(0xD8, 0x6F, 0xD0);

    private sealed class ActorView
    {
        public required PreviewActor Actor { get; init; }
        public required int[] Parents { get; init; }
        public required bool[] IsLeft { get; init; }
        public required int HeadIndex { get; init; }
        public required Material Bone { get; init; }
        public required Material Left { get; init; }
        public CanonicalMapping? Mapping { get; set; }
        public MotionClip Clip => Actor.Clip;

        public Vector3[] Positions(double t) => Map(Clip.GlobalPositions(t));
        public Vector3[] Map(Vector3[] canonical) => Mapping?.Apply(canonical) ?? canonical;

        public Vector3 MapPoint(Vector3 canonical, Vector3[] canonicalPose)
        {
            if (Mapping is null) return canonical;
            var hips = canonicalPose[0];
            var hipsOut = Mapping.OffsetGltf + (hips - Mapping.Origin) * Mapping.TravelScale;
            return hipsOut + (canonical - hips) * Mapping.BodyScale;
        }
    }

    private readonly Dictionary<string, Material> materials = new();
    private readonly Material propMaterial;
    private readonly List<ActorView> actors = [];
    private SkinnedGlbModel? model;
    private double duration;

    private Vector3 lastHips;
    private bool hasHips;
    private Vector3D heading = new(0, 0, 1); // actor 1's forward at t=0, flattened to the floor
    private Vector3D leftward = new(1, 0, 0);
    private double lastTime;

    public SkeletonViewport()
    {
        InitializeComponent();
        foreach (var (status, color) in StatusColors)
            materials[status] = Material(color);
        propMaterial = Material(PropColor);
        Focusable = true;
        PreviewKeyDown += OnKeyDown;
        Clear();
    }

    private bool ShowSkeleton => model is null || ModeSkeleton.IsChecked == true || ModeBoth.IsChecked == true;
    private bool ShowModel => model is not null && (ModeModel.IsChecked == true || ModeBoth.IsChecked == true);

    public void Load(MotionClip value) => LoadScene(PreviewScene.Single(value));

    public void LoadScene(PreviewScene scene)
    {
        if (scene.Actors.Count == 0) { Clear(); return; }
        actors.Clear();
        for (var a = 0; a < scene.Actors.Count; a++)
        {
            var actor = scene.Actors[a];
            var joints = actor.Clip.Joints;
            var (bone, left) = ActorColors[a % ActorColors.Length];
            actors.Add(new ActorView
            {
                Actor = actor,
                Parents = joints.Select(j => j.ParentIndex).ToArray(),
                IsLeft = joints.Select(j => j.Id.StartsWith("left_", StringComparison.Ordinal)).ToArray(),
                HeadIndex = IndexOf(joints, "head"),
                Bone = Material(bone),
                Left = Material(left),
            });
        }
        duration = actors.Max(a => a.Clip.Duration);

        model = null;
        Character.Content = null;
        try
        {
            model = SkinnedGlbModel.TryLoad(scene.PreviewGlbPath);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException
                                       or SharpGLTF.Validation.DataException)
        {
            ModelStatus.Text = $"Model preview unavailable: {ex.Message}";
        }
        if (model is not null)
        {
            foreach (var view in actors)
                view.Mapping = model.Mappings.GetValueOrDefault(view.Actor.ActorId);
            Character.Content = model.Root;
            ModelStatus.Text = string.Empty;
            if (ModeSkeleton.IsChecked == true) ModeBoth.IsChecked = true;
        }
        ModePanel.Visibility = model is null ? Visibility.Collapsed : Visibility.Visible;

        ComputeHeading(actors[0]);
        hasHips = false;
        EmptyState.Visibility = Visibility.Collapsed;
        BuildRootPaths();
        ShowTime(0);
        FrameFront(animate: false);
    }

    public void Clear()
    {
        actors.Clear();
        model = null;
        Skeleton.Content = null;
        Character.Content = null;
        RootPath.Points = new Point3DCollection();
        EmptyState.Visibility = Visibility.Visible;
        ModePanel.Visibility = Visibility.Collapsed;
        ModelStatus.Text = string.Empty;
        Readout.Text = string.Empty;
    }

    public void ShowTime(double seconds)
    {
        if (actors.Count == 0) return;
        lastTime = seconds;

        if (ShowModel)
        {
            model!.ShowTime(seconds);
            Character.Content = model.Root;
        }
        else
        {
            Character.Content = null;
        }

        var group = new Model3DGroup();
        var readout = new List<string>();
        Vector3? firstHips = null;
        foreach (var view in actors)
        {
            var pose = view.Clip.Sample(seconds);
            var canonical = view.Clip.GlobalPositions(pose);
            var positions = view.Map(canonical);
            firstHips ??= positions[0];

            if (ShowSkeleton) AddSkeleton(group, view, positions, pose.Status);
            var propText = string.Empty;
            foreach (var prop in view.Actor.Props)
            {
                var (grip, tip, status) = prop.Sample(seconds);
                if (ShowSkeleton)
                {
                    var props = new MeshBuilder(true, false);
                    props.AddCylinder(view.MapPoint(grip, canonical), view.MapPoint(tip, canonical), PropRadius * 2, 10);
                    group.Children.Add(Model(props, propMaterial));
                    var end = new MeshBuilder(true, false);
                    end.AddSphere(view.MapPoint(grip, canonical), JointRadius, 10, 6);
                    group.Children.Add(Model(end, materials.GetValueOrDefault(status, propMaterial)));
                }
                propText += $"   {prop.PropId} {status}";
            }

            var hips = positions[0];
            var observed = pose.Status.Count(s => s == "observed");
            var label = actors.Count > 1 ? $"{view.Actor.DisplayName,-8}" : "hips";
            readout.Add($"{label}  x {hips.X,6:F2}  y {hips.Y,5:F2}  z {hips.Z,6:F2} m   " +
                        $"observed {observed}/{pose.Status.Length}   conf {pose.Confidence.Average():F2}{propText}");
        }
        group.Freeze();
        Skeleton.Content = group;

        var followed = firstHips!.Value;
        if (FollowToggle.IsChecked == true && hasHips)
        {
            // Translate the camera with actor 1's hips so travelling motion stays framed.
            var delta = followed - lastHips;
            Camera.Position += new Vector3D(delta.X, 0, delta.Z);
        }
        lastHips = followed;
        hasHips = true;
        Readout.Text = string.Join(Environment.NewLine, readout);
    }

    private void AddSkeleton(Model3DGroup group, ActorView view, Vector3[] positions, string[] status)
    {
        var bones = new MeshBuilder(true, false);
        var leftBones = new MeshBuilder(true, false);
        var jointsByStatus = new Dictionary<string, MeshBuilder>();
        for (var i = 0; i < positions.Length; i++)
        {
            var p = view.Parents[i];
            if (p >= 0)
                (view.IsLeft[i] ? leftBones : bones).AddCylinder(positions[p], positions[i], BoneRadius * 2, 12);
            if (!jointsByStatus.TryGetValue(status[i], out var builder))
                jointsByStatus[status[i]] = builder = new MeshBuilder(true, false);
            builder.AddSphere(positions[i], i == view.HeadIndex ? HeadRadius : JointRadius, 12, 8);
        }
        group.Children.Add(Model(bones, view.Bone));
        group.Children.Add(Model(leftBones, view.Left));
        foreach (var (s, builder) in jointsByStatus)
            group.Children.Add(Model(builder, materials.GetValueOrDefault(s, view.Bone)));
    }

    private void BuildRootPaths()
    {
        // Each actor's hips projected onto the floor, sampled at its clip frame rate.
        var points = new Point3DCollection();
        foreach (var view in actors)
        {
            var step = 1.0 / Math.Max(1, view.Clip.FrameRate);
            Vector3? previous = null;
            for (var t = 0.0; t <= view.Clip.Duration + 1e-9; t += step)
            {
                var hips = view.Positions(t)[0];
                var current = new Vector3(hips.X, 0.002f, hips.Z);
                if (previous is { } prev)
                {
                    points.Add(new Point3D(prev.X, prev.Y, prev.Z));
                    points.Add(new Point3D(current.X, current.Y, current.Z));
                }
                previous = current;
            }
        }
        RootPath.Points = points;
    }

    /// <summary>
    /// Real clips can face any direction (a subject facing the source camera faces -Z),
    /// so camera presets are relative to actor 1's facing at t=0:
    /// forward = left x up, from the shoulder line and the spine.
    /// </summary>
    private void ComputeHeading(ActorView view)
    {
        heading = new Vector3D(0, 0, 1);
        leftward = new Vector3D(1, 0, 0);
        var joints = view.Clip.Joints;
        int leftArm = IndexOf(joints, "left_upper_arm"), rightArm = IndexOf(joints, "right_upper_arm");
        var neck = IndexOf(joints, "neck");
        if (leftArm < 0 || rightArm < 0 || neck < 0) return;
        var p = view.Clip.GlobalPositions(0);
        var forward = Vector3.Cross(p[leftArm] - p[rightArm], p[neck] - p[0]);
        var flat = new Vector3D(forward.X, 0, forward.Z);
        if (flat.Length < 1e-4) return;
        flat.Normalize();
        heading = flat;
        leftward = Vector3D.CrossProduct(new Vector3D(0, 1, 0), heading); // Y x Z = X (subject-left)
    }

    private static int IndexOf(IReadOnlyList<Joint> joints, string id)
    {
        for (var i = 0; i < joints.Count; i++)
            if (joints[i].Id == id) return i;
        return -1;
    }

    // ---- camera presets -------------------------------------------------------------

    private Point3D Target()
    {
        if (!hasHips) return new Point3D(0, 0.76, 0);
        if (actors.Count > 1)
        {
            // Frame the pair: midpoint of all hips at the current time.
            var hips = actors.Select(a => a.Positions(lastTime)[0]).ToArray();
            var mid = hips.Aggregate(Vector3.Zero, (s, h) => s + h) / hips.Length;
            return new Point3D(mid.X, mid.Y * 0.8, mid.Z);
        }
        return new Point3D(lastHips.X, lastHips.Y * 0.8, lastHips.Z);
    }

    private double Distance => actors.Count > 1 ? 6.0 : 4.8;
    private void FrameFront(bool animate = true) => LookFrom(heading + new Vector3D(0, 0.15, 0), Distance, animate);
    private void FrameSide() => LookFrom(leftward + new Vector3D(0, 0.1, 0), Distance, true);

    // MediaPipe's camera looks along canonical +Z (docs/conventions.md, solver basis),
    // so the source camera sits on the -Z side of the subject.
    private void FrameCamera() => LookFrom(new Vector3D(0, 0.05, -1), Distance, true);
    private void FrameTop() => LookFrom(new Vector3D(0, 1, 0.0001), Distance + 0.2, true);

    private void LookFrom(Vector3D direction, double distance, bool animate)
    {
        direction.Normalize();
        var target = Target();
        var position = target + direction * distance;
        var up = Math.Abs(direction.Y) > 0.99 ? new Vector3D(0, 0, -1) : new Vector3D(0, 1, 0);
        View.SetView(position, target - position, up, animate ? 300 : 0);
    }

    private void FrameAll()
    {
        if (actors.Count == 0) { FrameFront(); return; }
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var step = Math.Max(duration / 60, 1e-3);
        foreach (var view in actors)
            for (var t = 0.0; t <= view.Clip.Duration + 1e-9; t += step)
                foreach (var p in view.Positions(t))
                {
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
        var center = (min + max) / 2;
        var radius = Math.Max((max - min).Length() / 2, 0.5);
        var distance = radius / Math.Tan(Camera.FieldOfView * Math.PI / 360) * 1.15;
        var target = new Point3D(center.X, center.Y, center.Z);
        var dir = new Vector3D(0.35, 0.25, 1);
        dir.Normalize();
        var position = target + dir * distance;
        View.SetView(position, target - position, new Vector3D(0, 1, 0), 300);
    }

    private void FrontClick(object sender, RoutedEventArgs e) => FrameFront();
    private void SideClick(object sender, RoutedEventArgs e) => FrameSide();
    private void TopClick(object sender, RoutedEventArgs e) => FrameTop();
    private void FitClick(object sender, RoutedEventArgs e) => FrameAll();
    private void CameraClick(object sender, RoutedEventArgs e) => FrameCamera();

    private void ModeChanged(object sender, RoutedEventArgs e)
    {
        if (actors.Count > 0) ShowTime(lastTime);
    }

    private void GridToggled(object sender, RoutedEventArgs e)
    {
        if (Floor is not null) Floor.Visible = GridToggle.IsChecked == true;
    }

    private void PathToggled(object sender, RoutedEventArgs e)
    {
        if (RootPath is not null) RootPath.Thickness = PathToggle.IsChecked == true ? 2 : 0;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.D1 or Key.NumPad1: FrameFront(); break;
            case Key.D2 or Key.NumPad2: FrameSide(); break;
            case Key.D3 or Key.NumPad3: FrameTop(); break;
            case Key.D4 or Key.NumPad4: FrameCamera(); break;
            case Key.F: FrameAll(); break;
            case Key.M when model is not null: CycleMode(); break;
            default: return;
        }
        e.Handled = true;
    }

    private void CycleMode()
    {
        if (ModeSkeleton.IsChecked == true) ModeModel.IsChecked = true;
        else if (ModeModel.IsChecked == true) ModeBoth.IsChecked = true;
        else ModeSkeleton.IsChecked = true;
    }

    // ---- mesh helpers ---------------------------------------------------------------

    private static Material Material(Color color)
    {
        var group = new MaterialGroup();
        group.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
        group.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 40));
        group.Freeze();
        return group;
    }

    private static GeometryModel3D Model(MeshBuilder builder, Material material)
    {
        var mesh = new WpfMesh();
        var positions = new Point3DCollection(builder.Positions.Count);
        foreach (var p in builder.Positions) positions.Add(new Point3D(p.X, p.Y, p.Z));
        mesh.Positions = positions;
        if (builder.Normals is { Count: > 0 } normals)
        {
            var wpfNormals = new Vector3DCollection(normals.Count);
            foreach (var n in normals) wpfNormals.Add(new Vector3D(n.X, n.Y, n.Z));
            mesh.Normals = wpfNormals;
        }
        mesh.TriangleIndices = new Int32Collection(builder.TriangleIndices);
        mesh.Freeze();
        return new GeometryModel3D(mesh, material);
    }
}

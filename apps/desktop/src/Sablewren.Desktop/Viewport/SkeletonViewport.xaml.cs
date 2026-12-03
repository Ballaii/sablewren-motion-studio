using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using HelixToolkit.Geometry;
using Sablewren.Core.Motion;
using Point3D = System.Windows.Media.Media3D.Point3D;
using Vector3D = System.Windows.Media.Media3D.Vector3D;
using WpfMesh = System.Windows.Media.Media3D.MeshGeometry3D;

namespace Sablewren.Desktop.Viewport;

/// <summary>
/// Skeleton-first motion preview. Draws the canonical skeleton (meters, Y-up, +Z forward,
/// +X subject-left; docs/conventions.md) without axis conversion, a floor grid and the
/// approximate root path. Joints are coloured by solver status.
/// </summary>
public partial class SkeletonViewport : UserControl, IMotionPreview
{
    private const float BoneRadius = 0.018f;
    private const float JointRadius = 0.028f;
    private const float HeadRadius = 0.09f;

    private static readonly Dictionary<string, Color> StatusColors = new()
    {
        ["observed"] = Color.FromRgb(0xE6, 0xE7, 0xEA),
        ["inferred"] = Color.FromRgb(0xE0, 0xA4, 0x4A),
        ["held"] = Color.FromRgb(0xE0, 0x7B, 0x39),
        ["missing"] = Color.FromRgb(0xE5, 0x53, 0x4B),
    };

    private static readonly Color BoneColor = Color.FromRgb(0x9A, 0xA3, 0xB2);
    private static readonly Color LeftSideColor = Color.FromRgb(0x6F, 0xB3, 0xE8);

    private readonly Dictionary<string, Material> materials = new();
    private readonly Material boneMaterial;
    private readonly Material leftBoneMaterial;

    private MotionClip? clip;
    private int[] parents = [];
    private bool[] isLeft = [];
    private int headIndex = -1;
    private Vector3 lastHips;
    private bool hasHips;
    private Vector3D heading = new(0, 0, 1); // subject's forward at t=0, flattened to the floor
    private Vector3D leftward = new(1, 0, 0);
    private int leftArm = -1, rightArm = -1, neck = -1;

    public SkeletonViewport()
    {
        InitializeComponent();
        foreach (var (status, color) in StatusColors)
            materials[status] = Material(color);
        boneMaterial = Material(BoneColor);
        leftBoneMaterial = Material(LeftSideColor);
        Focusable = true;
        PreviewKeyDown += OnKeyDown;
        Clear();
    }

    public void Load(MotionClip value)
    {
        clip = value;
        var joints = value.Joints;
        var index = joints.Select((j, i) => (j.Id, i)).ToDictionary(p => p.Id, p => p.i);
        parents = joints.Select(j => j.ParentIndex).ToArray();
        isLeft = joints.Select(j => j.Id.StartsWith("left_", StringComparison.Ordinal)).ToArray();
        headIndex = index.GetValueOrDefault("head", -1);
        leftArm = index.GetValueOrDefault("left_upper_arm", -1);
        rightArm = index.GetValueOrDefault("right_upper_arm", -1);
        neck = index.GetValueOrDefault("neck", -1);
        ComputeHeading(value);
        hasHips = false;
        EmptyState.Visibility = Visibility.Collapsed;
        BuildRootPath();
        ShowTime(0);
        FrameFront(animate: false);
    }

    public void Clear()
    {
        clip = null;
        Skeleton.Content = null;
        RootPath.Points = new Point3DCollection();
        EmptyState.Visibility = Visibility.Visible;
        Readout.Text = string.Empty;
    }

    public void ShowTime(double seconds)
    {
        if (clip is null) return;
        var pose = clip.Sample(seconds);
        var positions = clip.GlobalPositions(pose);

        var bones = new MeshBuilder(true, false);
        var leftBones = new MeshBuilder(true, false);
        var jointsByStatus = new Dictionary<string, MeshBuilder>();
        for (var i = 0; i < positions.Length; i++)
        {
            var p = parents[i];
            if (p >= 0)
                (isLeft[i] ? leftBones : bones).AddCylinder(positions[p], positions[i], BoneRadius * 2, 12);
            var status = pose.Status[i];
            if (!jointsByStatus.TryGetValue(status, out var builder))
                jointsByStatus[status] = builder = new MeshBuilder(true, false);
            builder.AddSphere(positions[i], i == headIndex ? HeadRadius : JointRadius, 12, 8);
        }

        var group = new Model3DGroup();
        group.Children.Add(Model(bones, boneMaterial));
        group.Children.Add(Model(leftBones, leftBoneMaterial));
        foreach (var (status, builder) in jointsByStatus)
            group.Children.Add(Model(builder, materials.GetValueOrDefault(status, boneMaterial)));
        group.Freeze();
        Skeleton.Content = group;

        var hips = positions[0];
        if (FollowToggle.IsChecked == true && hasHips)
        {
            // Translate the camera with the hips so travelling motion stays framed.
            var delta = hips - lastHips;
            Camera.Position += new Vector3D(delta.X, 0, delta.Z);
        }
        lastHips = hips;
        hasHips = true;

        var observed = pose.Status.Count(s => s == "observed");
        Readout.Text = $"hips  x {hips.X,6:F2}  y {hips.Y,5:F2}  z {hips.Z,6:F2} m   " +
                       $"observed {observed}/{pose.Status.Length}   conf {pose.Confidence.Average():F2}";
    }

    private void BuildRootPath()
    {
        if (clip is null) return;
        // Hips projected onto the floor, sampled at the clip frame rate.
        var step = 1.0 / Math.Max(1, clip.FrameRate);
        var points = new Point3DCollection();
        Vector3? previous = null;
        for (var t = 0.0; t <= clip.Duration + 1e-9; t += step)
        {
            var hips = clip.GlobalPositions(t)[0];
            var current = new Vector3(hips.X, 0.002f, hips.Z);
            if (previous is { } prev)
            {
                points.Add(new Point3D(prev.X, prev.Y, prev.Z));
                points.Add(new Point3D(current.X, current.Y, current.Z));
            }
            previous = current;
        }
        RootPath.Points = points;
    }

    /// <summary>
    /// Real clips can face any direction (a subject facing the source camera faces -Z),
    /// so camera presets are relative to the subject's facing at t=0:
    /// forward = left x up, from the shoulder line and the spine.
    /// </summary>
    private void ComputeHeading(MotionClip value)
    {
        heading = new Vector3D(0, 0, 1);
        leftward = new Vector3D(1, 0, 0);
        if (leftArm < 0 || rightArm < 0 || neck < 0) return;
        var p = value.GlobalPositions(0);
        var left = p[leftArm] - p[rightArm];
        var up = p[neck] - p[0];
        var forward = Vector3.Cross(left, up);
        var flat = new Vector3D(forward.X, 0, forward.Z);
        if (flat.Length < 1e-4) return;
        flat.Normalize();
        heading = flat;
        leftward = Vector3D.CrossProduct(new Vector3D(0, 1, 0), heading); // Y x Z = X (subject-left)
    }

    // ---- camera presets -------------------------------------------------------------

    private Point3D Target()
    {
        var y = (hasHips ? lastHips.Y : 0.95f) * 0.8f;
        return hasHips ? new Point3D(lastHips.X, y, lastHips.Z) : new Point3D(0, y, 0);
    }

    private void FrameFront(bool animate = true) => LookFrom(heading + new Vector3D(0, 0.15, 0), 4.8, animate);
    private void FrameSide() => LookFrom(leftward + new Vector3D(0, 0.1, 0), 4.8, true);

    // MediaPipe's camera looks along canonical +Z (docs/conventions.md, solver basis),
    // so the source camera sits on the -Z side of the subject.
    private void FrameCamera() => LookFrom(new Vector3D(0, 0.05, -1), 4.8, true);
    private void FrameTop() => LookFrom(new Vector3D(0, 1, 0.0001), 5.0, true);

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
        if (clip is null) { FrameFront(); return; }
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var step = Math.Max(clip.Duration / 60, 1e-3);
        for (var t = 0.0; t <= clip.Duration + 1e-9; t += step)
            foreach (var p in clip.GlobalPositions(t))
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
            default: return;
        }
        e.Handled = true;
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

using System.Numerics;
using System.Text.RegularExpressions;
using Sablewren.Core.Contracts;

namespace Sablewren.Core.Motion;

public sealed record MotionPose(Vector3 RootTranslation, Quaternion[] Rotations, double[] Confidence, string[] Status);

public sealed class MotionClip
{
    public MotionDocument Document { get; }
    public IReadOnlyList<Joint> Joints => Document.Skeleton.Joints;
    public double Duration => Document.Timing.DurationS;
    public double FrameRate => Document.Timing.NominalFps ?? 30;
    public static MotionClip Load(string path) => new(ContractJson.Read<MotionDocument>(path));
    public MotionClip(MotionDocument document)
    {
        Document = document;
        Validate();
    }
    private static bool VectorValid(double[] v, int length) => v.Length == length && v.All(double.IsFinite);
    private static bool QuaternionValid(double[] q) => VectorValid(q, 4) && Math.Abs(q.Sum(v => v * v) - 1) < 2e-6;
    private void Validate()
    {
        var d = Document;
        if (!Regex.IsMatch(d.SchemaVersion, @"^motion/1\.\d+$")) throw new InvalidDataException("Unsupported motion major version.");
        var s = d.Samples;
        var n = s.TimeS.Length;
        if (Joints.Count == 0 || n == 0 || s.RootTranslationM.Length != n || s.RotationsXyzw.Length != n ||
            s.SourceFrameIndex.Length != n || s.Confidence.Length != n || s.Status.Length != n ||
            !double.IsFinite(Duration) || Duration < 0 || !double.IsFinite(FrameRate) || FrameRate <= 0 ||
            s.TimeS[0] != 0 || s.TimeS[^1] > Duration || d.RootMotion.Mode is not ("approximate" or "in_place"))
            throw new InvalidDataException("Invalid motion dimensions or timing.");
        for (var j = 0; j < Joints.Count; j++)
        {
            var joint = Joints[j];
            if (joint.ParentIndex < -1 || joint.ParentIndex >= j || (j == 0 ? joint.ParentIndex != -1 : joint.ParentIndex == -1) ||
                !VectorValid(joint.RestTranslationM, 3) || !QuaternionValid(joint.RestRotationXyzw))
                throw new InvalidDataException("Invalid skeleton hierarchy or rest transform.");
        }
        for (var i = 0; i < n; i++)
        {
            if (!double.IsFinite(s.TimeS[i]) || (i > 0 && s.TimeS[i] <= s.TimeS[i - 1]) ||
                s.SourceFrameIndex[i] < 0 || !VectorValid(s.RootTranslationM[i], 3) ||
                s.RotationsXyzw[i].Length != Joints.Count || s.Confidence[i].Length != Joints.Count || s.Status[i].Length != Joints.Count ||
                s.RotationsXyzw[i].Any(q => !QuaternionValid(q)) || s.Confidence[i].Any(c => !double.IsFinite(c) || c < 0 || c > 1) ||
                s.Status[i].Any(status => status is not ("observed" or "inferred" or "held" or "missing")))
                throw new InvalidDataException("Invalid motion sample.");
        }
        if (d.Actor is { } actor && (actor.ActorId is not ("a0" or "a1") || actor.TrackId < 0))
            throw new InvalidDataException("Invalid motion actor.");
        if (d.Props is { } props)
        {
            if (props.Select(p => p.PropId).Distinct().Count() != props.Length)
                throw new InvalidDataException("Duplicate motion prop.");
            foreach (var prop in props)
            {
                var p = prop.Samples;
                if (string.IsNullOrWhiteSpace(prop.PropId) || string.IsNullOrWhiteSpace(prop.Kind) ||
                    prop.Grip is not ("auto" or "two_hand" or "right_hand" or "left_hand") ||
                    !double.IsFinite(prop.LengthM) || prop.LengthM <= 0 || p.TranslationM.Length != n ||
                    p.RotationXyzw.Length != n || p.Confidence.Length != n || p.Status.Length != n ||
                    p.TranslationM.Any(v => !VectorValid(v, 3)) || p.RotationXyzw.Any(q => !QuaternionValid(q)) ||
                    p.Confidence.Any(c => !double.IsFinite(c) || c < 0 || c > 1) ||
                    p.Status.Any(status => status is not ("observed" or "inferred" or "held" or "missing")))
                    throw new InvalidDataException("Invalid prop samples.");
                for (var i = 1; i < n; i++)
                    if (p.RotationXyzw[i].Zip(p.RotationXyzw[i - 1], (a, b) => a * b).Sum() < -1e-12)
                        throw new InvalidDataException("Prop quaternion sign discontinuity.");
            }
        }
    }
    public static Vector3 Vector(double[] v) => new((float)v[0], (float)v[1], (float)v[2]);
    public static Quaternion Rotation(double[] q) => Quaternion.Normalize(new((float)q[0], (float)q[1], (float)q[2], (float)q[3]));
    public MotionPose Sample(double seconds)
    {
        if (!double.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        var s = Document.Samples;
        var t = Math.Clamp(seconds, 0, s.TimeS[^1]);
        var index = Array.BinarySearch(s.TimeS, t);
        var a = index >= 0 ? index : Math.Max(0, ~index - 1);
        var b = Math.Min(a + 1, s.TimeS.Length - 1);
        var u = a == b ? 0 : (float)((t - s.TimeS[a]) / (s.TimeS[b] - s.TimeS[a]));
        return new(Vector3.Lerp(Vector(s.RootTranslationM[a]), Vector(s.RootTranslationM[b]), u),
            Enumerable.Range(0, Joints.Count).Select(j => Quaternion.Slerp(Rotation(s.RotationsXyzw[a][j]), Rotation(s.RotationsXyzw[b][j]), u)).ToArray(),
            Enumerable.Range(0, Joints.Count).Select(j => s.Confidence[a][j] * (1 - u) + s.Confidence[b][j] * u).ToArray(),
            s.Status[u < .5 ? a : b].ToArray());
    }
    public Vector3[] GlobalPositions(double seconds) => GlobalPositions(Sample(seconds));
    public Vector3[] GlobalPositions(MotionPose pose)
    {
        var positions = new Vector3[Joints.Count];
        var rotations = new Quaternion[Joints.Count];
        for (var j = 0; j < Joints.Count; j++)
        {
            var joint = Joints[j];
            var local = Rotation(joint.RestRotationXyzw) * pose.Rotations[j];
            var translation = Vector(joint.RestTranslationM);
            if (joint.ParentIndex < 0)
            {
                positions[j] = translation + pose.RootTranslation;
                rotations[j] = local;
            }
            else
            {
                var p = joint.ParentIndex;
                positions[j] = positions[p] + Vector3.Transform(translation, rotations[p]);
                rotations[j] = Quaternion.Normalize(rotations[p] * local);
            }
        }
        return positions;
    }
}

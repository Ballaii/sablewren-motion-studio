using System.Numerics;
using Sablewren.Core.Motion;

namespace Sablewren.Desktop.Viewport;

/// <summary>A held object solved from the hands (motion/1.1 <c>props[]</c>), canonical world space.</summary>
public sealed record PreviewProp(
    string PropId, string Kind, double LengthM, double[] Times,
    Vector3[] Translations, Quaternion[] Rotations, string[] Status)
{
    /// <summary>Grip origin and tip at <paramref name="seconds"/> (local +Y runs grip to tip).</summary>
    public (Vector3 Grip, Vector3 Tip, string Status) Sample(double seconds)
    {
        if (Times.Length == 0) return (Vector3.Zero, Vector3.Zero, "missing");
        var t = seconds + Times[0];
        var i = Array.BinarySearch(Times, t);
        if (i < 0) i = ~i - 1;
        i = Math.Clamp(i, 0, Times.Length - 1);
        var j = Math.Min(i + 1, Times.Length - 1);
        var f = j == i ? 0f : (float)Math.Clamp((t - Times[i]) / (Times[j] - Times[i]), 0, 1);
        var grip = Vector3.Lerp(Translations[i], Translations[j], f);
        var rot = Quaternion.Slerp(Rotations[i], Rotations[j], f);
        var tip = grip + Vector3.Transform(Vector3.UnitY, rot) * (float)LengthM;
        return (grip, tip, Status[f < 0.5f ? i : j]);
    }
}

public sealed record PreviewActor(string ActorId, string DisplayName, MotionClip Clip)
{
    public IReadOnlyList<PreviewProp> Props { get; init; } = [];
}

public sealed record PreviewScene(IReadOnlyList<PreviewActor> Actors, string? PreviewGlbPath)
{
    public static PreviewScene Single(MotionClip clip, string? glb = null) =>
        new([new PreviewActor("a0", "Actor 1", clip)], glb);
}

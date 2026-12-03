using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sablewren.Core.Contracts;

public static class ContractJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };
    public static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options)
        ?? throw new InvalidDataException($"Empty document: {path}");
    public static void Write<T>(string path, T value) => File.WriteAllText(path, JsonSerializer.Serialize(value, Options));
}

public sealed record JobDocument(string JobId, string SourcePath, string OutputDir)
{
    public string SchemaVersion { get; init; } = "job/1.0";
    public double TrimStartS { get; init; }
    public double? TrimEndS { get; init; }
    public string? ModelPath { get; init; }
    public string? BlenderPath { get; init; }
    public string? RigPath { get; init; }
    public int MaxPeople { get; init; } = 1;
    public string[]? ActorRigs { get; init; }
    public PropSettings? Prop { get; init; }
    public void Validate()
    {
        if (SchemaVersion is not ("job/1.0" or "job/1.1") || string.IsNullOrWhiteSpace(JobId) || !double.IsFinite(TrimStartS) || TrimStartS < 0 ||
            (TrimEndS is double end && (!double.IsFinite(end) || end <= TrimStartS)))
            throw new InvalidDataException("Invalid job version, identifier or trim range.");
        if (MaxPeople is < 1 or > 2 || ActorRigs?.Length > 2)
            throw new InvalidDataException("People must be 1 or 2, with at most two rigs.");
        Prop?.Validate(MaxPeople);
        foreach (var path in new[] { SourcePath, OutputDir, ModelPath, BlenderPath, RigPath }.Concat(ActorRigs ?? []).Where(p => p is not null))
            if (!Path.IsPathFullyQualified(path!)) throw new InvalidDataException($"Job paths must be absolute: {path}");
    }
}

public sealed record PropSettings
{
    public string Mode { get; init; } = "off";
    public string Grip { get; init; } = "auto";
    public double LengthM { get; init; } = 0.9;
    public string ActorId { get; init; } = "a0";
    public void Validate(int maxPeople)
    {
        if (Mode is not ("off" or "from_hands") || Grip is not ("auto" or "two_hand" or "right_hand" or "left_hand") ||
            !double.IsFinite(LengthM) || LengthM <= 0 || ActorId is not ("a0" or "a1") || (ActorId == "a1" && maxPeople < 2))
            throw new InvalidDataException("Invalid prop settings or actor.");
    }
}

public sealed record Artifact(string Kind, string Path, string Sha256, string? Schema = null, string? ActorId = null);
public sealed record RunManifest(string Protocol, string JobId, Artifact[] Artifacts)
{
    public string? RootMotion { get; init; }
    public Dictionary<string, JsonElement>? Stats { get; init; }
    public static RunManifest Load(string path)
    {
        var result = ContractJson.Read<RunManifest>(path);
        if (result.Protocol != "worker/1" || string.IsNullOrWhiteSpace(result.JobId) || result.Artifacts is null ||
            result.Artifacts.Any(a => a is null || string.IsNullOrWhiteSpace(a.Kind) || string.IsNullOrWhiteSpace(a.Path) || string.IsNullOrWhiteSpace(a.Sha256)))
            throw new InvalidDataException("Invalid manifest or unsupported protocol.");
        return result;
    }
    public static string ArtifactPath(string manifestPath, Artifact artifact)
    {
        var root = Path.GetFullPath(Path.GetDirectoryName(manifestPath)!);
        var path = Path.GetFullPath(Path.Combine(root, artifact.Path));
        if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Artifact escapes the run directory.");
        return path;
    }
}

public sealed record Producer(string Name, string Version);
public sealed record Joint(string Id, int ParentIndex, double[] RestTranslationM, double[] RestRotationXyzw);
public sealed record Skeleton(string SkeletonId, string SkeletonHash, Joint[] Joints);
public sealed record Timing(string SourceTimeBase, double TrimStartS, double TrimEndS, double DurationS, double? NominalFps);
public sealed record RootMotion(string Mode, double? FloorHeightM, string? Estimator);
public sealed record Samples(double[] TimeS, int[] SourceFrameIndex, double[][] RootTranslationM,
    double[][][] RotationsXyzw, double[][] Confidence, string[][] Status);
public sealed record MotionWarning(string Code, string Message, int[]? FrameRange, string? Joint);
public sealed record Tracker(string Name, string Version, string ModelSha256);
public sealed record ProcessingStep(string Stage, Dictionary<string, JsonElement> Params);
public sealed record Provenance(string SourceSha256, string RawLandmarksPath, Tracker Tracker,
    string SolverVersion, string? CalibrationId, ProcessingStep[] Processing);
public sealed record MotionDocument(string SchemaVersion, string ClipId, Producer Producer, Skeleton Skeleton,
    Timing Timing, RootMotion RootMotion, Samples Samples, Provenance Provenance, MotionWarning[]? Warnings)
{
    public MotionActor? Actor { get; init; }
    public MotionProp[]? Props { get; init; }
}
public sealed record MotionActor(string ActorId, int TrackId);
public sealed record PropSamples(double[][] TranslationM, double[][] RotationXyzw, double[] Confidence, string[] Status);
public sealed record MotionProp(string PropId, string Kind, string Grip, double LengthM, PropSamples Samples);
public sealed record ActorExports(string? AnimationFbx = null, string? CharacterFbx = null);
public sealed record SceneActor(string ActorId, string Motion, string? Rig = null, ActorExports? Exports = null);
public sealed record SceneProp(string PropId, string ActorId, string? Fbx = null);
public sealed record SceneDocument(string SchemaVersion, SceneActor[] Actors, SceneProp[] Props, string? PreviewGlb = null)
{
    public static SceneDocument Load(string path)
    {
        var scene = ContractJson.Read<SceneDocument>(path);
        if (scene.SchemaVersion != "scene/1.0" || scene.Actors is null || scene.Actors.Length is < 1 or > 2 ||
            scene.Props is null || scene.Actors.Any(a => a.ActorId is not ("a0" or "a1") || string.IsNullOrWhiteSpace(a.Motion)) ||
            scene.Actors.Select(a => a.ActorId).Distinct().Count() != scene.Actors.Length ||
            scene.Props.Select(p => p.PropId).Distinct().Count() != scene.Props.Length ||
            scene.Props.Any(p => string.IsNullOrWhiteSpace(p.PropId) || !scene.Actors.Any(a => a.ActorId == p.ActorId)))
            throw new InvalidDataException("Invalid scene or unsupported scene version.");
        return scene;
    }
    public static string ResolvePath(string scenePath, string relativePath)
    {
        if (Path.IsPathFullyQualified(relativePath)) throw new InvalidDataException("Scene artifacts must be relative.");
        return RunManifest.ArtifactPath(scenePath, new("scene_file", relativePath, "unused"));
    }
}

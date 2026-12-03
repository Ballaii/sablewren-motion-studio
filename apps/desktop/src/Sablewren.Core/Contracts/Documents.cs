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
    public void Validate()
    {
        if (SchemaVersion != "job/1.0" || string.IsNullOrWhiteSpace(JobId) || !double.IsFinite(TrimStartS) || TrimStartS < 0 ||
            (TrimEndS is double end && (!double.IsFinite(end) || end <= TrimStartS)))
            throw new InvalidDataException("Invalid job version, identifier or trim range.");
        foreach (var path in new[] { SourcePath, OutputDir, ModelPath, BlenderPath, RigPath }.Where(p => p is not null))
            if (!Path.IsPathFullyQualified(path!)) throw new InvalidDataException($"Job paths must be absolute: {path}");
    }
}

public sealed record Artifact(string Kind, string Path, string Sha256, string? Schema = null);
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
    Timing Timing, RootMotion RootMotion, Samples Samples, Provenance Provenance, MotionWarning[]? Warnings);

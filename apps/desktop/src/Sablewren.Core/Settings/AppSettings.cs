using Sablewren.Core.Contracts;

namespace Sablewren.Core.Settings;

public sealed record AppSettings
{
    public string? RepoPath { get; set; }
    public string? WorkerPath { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.Never)]
    public string? BlenderPath { get; set; } = FindDefaultBlender(@"C:\Program Files\Blender Foundation");
    public string? ModelPath { get; set; }
    public string? DefaultRig { get; set; }
    public void ApplyRepositoryDefaults(string repository)
    {
        var rig = Path.Combine(repository, "test_assets", "models", "mannequin.fbx");
        if (string.IsNullOrWhiteSpace(DefaultRig) && File.Exists(rig)) DefaultRig = Path.GetFullPath(rig);
    }
    public string? LastProject { get; set; }
    private string[] recentRigs = [];
    public string[] RecentRigs
    {
        get => recentRigs;
        set => recentRigs = (value ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).Take(8).ToArray();
    }
    public void RememberRig(string path) => RecentRigs = new[] { Path.GetFullPath(path) }.Concat(RecentRigs).ToArray();
    public double ExportFps { get; set; } = 30;
    public const string DefaultBlender = @"C:\Program Files\Blender Foundation\Blender 5.2\blender.exe";
    internal static string? FindDefaultBlender(string root)
    {
        if (!Directory.Exists(root)) return null;
        return Directory.EnumerateDirectories(root, "Blender 5.*")
            .Select(directory => new { Path = Path.Combine(directory, "blender.exe"), Version = Version.TryParse(System.IO.Path.GetFileName(directory)["Blender ".Length..], out var version) ? version : null })
            .Where(candidate => candidate.Version?.Major == 5 && File.Exists(candidate.Path))
            .OrderByDescending(candidate => candidate.Version)
            .Select(candidate => candidate.Path)
            .FirstOrDefault();
    }
    public static string DataDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sablewren");
    public static string DefaultPath => Path.Combine(DataDirectory, "settings.json");
    public static string RunsDirectory => Path.Combine(DataDirectory, "runs");
    public static AppSettings Load(string? path = null) => File.Exists(path ?? DefaultPath) ? ContractJson.Read<AppSettings>(path ?? DefaultPath) : new();
    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { ContractJson.Write(temp, this); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

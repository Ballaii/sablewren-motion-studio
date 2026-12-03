using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Sablewren.Core.Contracts;

public sealed record AnimationClip(string Name, double StartS, double EndS)
{
    [JsonIgnore] public string RangeText => $"{TimeSpan.FromSeconds(StartS):mm\\:ss\\.ff} to {TimeSpan.FromSeconds(EndS):mm\\:ss\\.ff} ({EndS - StartS:0.0} s)";
    public void Validate()
    {
        if (string.IsNullOrEmpty(Name) || !Regex.IsMatch(Name, @"\A[A-Za-z0-9_-]+\z") ||
            !double.IsFinite(StartS) || !double.IsFinite(EndS) || StartS < 0 || EndS <= StartS)
            throw new InvalidDataException("Invalid clip name or range.");
    }
    public static string UniqueName(string text, IEnumerable<string> existing)
    {
        var name = Regex.Replace(text.Trim(), "[^A-Za-z0-9_-]", "_").Trim('_');
        if (name.Length == 0) name = "clip";
        // Windows treats these device names as reserved, even with an extension.
        if (Regex.IsMatch(name, "^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$", RegexOptions.IgnoreCase)) name = "clip_" + name;
        var names = existing.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var candidate = name;
        for (var suffix = 2; names.Contains(candidate); suffix++) candidate = $"{name}_{suffix}";
        return candidate;
    }
}

public sealed record ProjectDocument
{
    [JsonRequired]
    public string SchemaVersion { get; init; } = "project/1";
    [JsonRequired]
    public string Name { get; init; } = "Untitled";
    public string? SourcePath { get; init; }
    public double TrimStartS { get; init; }
    public double? TrimEndS { get; init; }
    [JsonRequired]
    public int MaxPeople { get; init; } = 1;
    [JsonRequired]
    public string[] ActorRigs { get; init; } = [];
    [JsonRequired]
    public PropSettings Prop { get; init; } = new();
    public string? RunDir { get; init; }
    [JsonRequired]
    public AnimationClip[] Clips { get; init; } = [];
    public static ProjectDocument Load(string path)
    {
        var project = ContractJson.Read<ProjectDocument>(path);
        project.Validate();
        return project;
    }
    public void Save(string path)
    {
        Validate();
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { ContractJson.Write(temp, this); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public void Validate()
    {
        if (SchemaVersion != "project/1" || string.IsNullOrWhiteSpace(Name) || !double.IsFinite(TrimStartS) || TrimStartS < 0 ||
            (TrimEndS is double end && (!double.IsFinite(end) || end <= TrimStartS)) || MaxPeople is < 1 or > 2 ||
            ActorRigs is null || ActorRigs.Any(string.IsNullOrWhiteSpace) || ActorRigs.Length > MaxPeople || Prop is null || Clips is null)
            throw new InvalidDataException("Invalid project version, name, trim or people.");
        foreach (var path in ActorRigs.Cast<string?>().Concat([SourcePath, RunDir]))
            if (path is not null && !Path.IsPathFullyQualified(path)) throw new InvalidDataException("Project paths must be absolute.");
        Prop.Validate(MaxPeople);
        foreach (var clip in Clips) { if (clip is null) throw new InvalidDataException("Invalid clip."); clip.Validate(); }
        if (Clips.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Clips.Length)
            throw new InvalidDataException("Clip names must be unique.");
    }
}

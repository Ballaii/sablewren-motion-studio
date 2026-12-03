using Sablewren.Core.Contracts;
using Sablewren.Core.Settings;
using Sablewren.Core.Worker;
using Xunit;
namespace Sablewren.Core.Tests;

public sealed class ProjectTests
{
    [Fact] public void ProjectRoundTripIncludesTrimRigsPropResultAndClips()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sablewren-project-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "study.sablewren");
            var project = new ProjectDocument
            {
                Name = "sword study", SourcePath = Path.Combine(directory, "source.mp4"), TrimStartS = 8, TrimEndS = 22,
                MaxPeople = 2, ActorRigs = [Path.Combine(directory, "rook.fbx"), Path.Combine(directory, "other.fbx")],
                Prop = new() { Mode = "from_hands", ActorId = "a1" }, RunDir = Path.Combine(directory, "missing-result"),
                Clips = [new("slash_01", 1.2, 2.85)]
            };
            project.Save(path); var loaded = ProjectDocument.Load(path);
            Assert.Equal(ContractJsonText(project), ContractJsonText(loaded));
            Assert.Contains("\"schema_version\": \"project/1\"", File.ReadAllText(path));
            Assert.Contains("\"start_s\": 1.2", File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
            Assert.False(Directory.Exists(loaded.RunDir));
        }
        finally { Directory.Delete(directory, true); }
    }
    private static string ContractJsonText(ProjectDocument document) => System.Text.Json.JsonSerializer.Serialize(document, ContractJson.Options);
    [Fact] public void InvalidProjectVersionsPathsRangesAndDuplicatesAreRejected()
    {
        var project = new ProjectDocument();
        foreach (var invalid in new[]
        {
            project with { SchemaVersion = "project/2" }, project with { TrimEndS = -1 }, project with { TrimStartS = double.NaN },
            project with { SourcePath = "relative.mp4" }, project with { MaxPeople = 3 },
            project with { Clips = [new("bad/name", 0, 1)] }, project with { Clips = [new("clip\n", 0, 1)] }, project with { Clips = [new("clip", 2, 1)] },
            project with { Clips = [new("Slash", 0, 1), new("slash", 1, 2)] }
        }) Assert.Throws<InvalidDataException>(invalid.Validate);
    }
    [Theory]
    [InlineData("slash 01!", "slash_01")]
    [InlineData("../", "clip")]
    [InlineData("", "clip")]
    [InlineData("CON", "clip_CON")]
    [InlineData("run-fast_2", "run-fast_2")]
    public void ClipNamesAreSafe(string input, string expected) => Assert.Equal(expected, AnimationClip.UniqueName(input, []));
    [Fact] public void ClipNamesAreUniqueIgnoringCaseAndExistingSuffixes()
        => Assert.Equal("Slash_3", AnimationClip.UniqueName("Slash", ["slash", "SLASH_2"]));
    [Fact] public void RecentRigsKeepEightMostRecentUniquePaths()
    {
        var settings = new AppSettings();
        for (var i = 0; i < 10; i++) settings.RememberRig(Path.GetFullPath($"rig{i}.fbx"));
        settings.RememberRig(Path.GetFullPath("rig5.fbx"));
        Assert.Equal(8, settings.RecentRigs.Length);
        Assert.Equal(Path.GetFullPath("rig5.fbx"), settings.RecentRigs[0]);
        Assert.Equal(8, settings.RecentRigs.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
    [Fact] public void ClipExportWorkerCommandPreservesSpacedPaths()
    {
        var repository = WorkerLocator.FindRepository();
        var settings = new AppSettings { RepoPath = repository };
        var run = Path.Combine(repository, "run with spaces");
        var clips = Path.Combine(run, "clips.json");
        var command = WorkerLocator.LocateClipExport(settings, run, clips);
        Assert.Equal(new[] { "export-clips", "--run", run, "--clips", clips }, command.Arguments.TakeLast(5));
    }
}

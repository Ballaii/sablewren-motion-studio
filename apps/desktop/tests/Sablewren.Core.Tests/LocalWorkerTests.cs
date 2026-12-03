using Sablewren.Core.Contracts;
using Sablewren.Core.Motion;
using Sablewren.Core.Settings;
using Sablewren.Core.Worker;
using Xunit;
using Xunit.Abstractions;
namespace Sablewren.Core.Tests;
public sealed class LocalJobAttribute : FactAttribute
{
    public LocalJobAttribute()
    {
        if (Environment.GetEnvironmentVariable("SABLEWREN_LOCAL_JOB") != "1" || Environment.GetEnvironmentVariable("CI") is not null)
            Skip = "Private media/Blender; opt in with SABLEWREN_LOCAL_JOB=1 outside CI.";
    }
}
public sealed class LocalWorkerTests(ITestOutputHelper output)
{
    [LocalJob, Trait("Category", "LocalOnly")]
    public async Task RealFiveSecondBlenderJob()
    {
        var repo = WorkerLocator.FindRepository();
        var source = Path.Combine(repo, "test_assets/video/test_01.mp4");
        var rig = Path.Combine(repo, "test_assets/models/mannequin.fbx");
        Assert.True(File.Exists(source)); Assert.True(File.Exists(rig)); Assert.True(File.Exists(AppSettings.DefaultBlender));
        var id = $"desktop-proof-{Guid.NewGuid():N}";
        var directory = Path.Combine(repo, "out", id); Directory.CreateDirectory(directory);
        var job = new JobDocument(id, source, directory) { TrimStartS = .04, TrimEndS = 5.04, BlenderPath = AppSettings.DefaultBlender, RigPath = rig };
        job.Validate(); var path = Path.Combine(directory, "job.json"); ContractJson.Write(path, job);
        await using var worker = WorkerClient.Start(WorkerLocator.Locate(new() { RepoPath = repo }, path), id);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var events = new List<WorkerEvent>();
        await foreach (var item in worker.ReadEventsAsync(timeout.Token)) events.Add(item);
        var result = await worker.Completion;
        File.WriteAllLines(Path.Combine(directory, "stderr.log"), result.StandardError);
        output.WriteLine(directory); Assert.True(result.Succeeded, string.Join("\n", result.ProtocolIssues.Concat(result.StandardError)));
        Assert.Equal("completed", events[^1].Type);
        var manifest = RunManifest.Load(Path.Combine(directory, "manifest.json"));
        Assert.Contains(manifest.Artifacts, a => a.Kind == "scene");
        Assert.Contains(manifest.Artifacts, a => a.Kind == "preview_glb");
        Assert.Contains(manifest.Artifacts, a => a.Path == "exports/animation.fbx");
        Assert.Contains(manifest.Artifacts, a => a.Path == "exports/character.fbx");
        foreach (var artifact in manifest.Artifacts)
        {
            var artifactPath = RunManifest.ArtifactPath(Path.Combine(directory, "manifest.json"), artifact);
            Assert.True(File.Exists(artifactPath));
            var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(artifactPath)));
            Assert.Equal(artifact.Sha256, hash);
        }
        var clip = MotionClip.Load(Path.Combine(directory, "motion.json"));
        Assert.Equal(125, clip.Document.Samples.TimeS.Length); Assert.Equal(5, clip.Duration, 6);
    }
}

using System.Numerics;
using Sablewren.Core.Contracts;
using Sablewren.Core.Motion;
using Sablewren.Core.Settings;
using Xunit;
namespace Sablewren.Core.Tests;
public sealed class MotionTests
{
    private static MotionDocument Fixture() => ContractJson.Read<MotionDocument>(Path.Combine(AppContext.BaseDirectory, "motion_synthetic_v1.json"));
    private static void Near(Vector3 actual, Vector3 expected) => Assert.True(Vector3.Distance(actual, expected) < 1e-5, $"{actual} != {expected}");
    [Fact] public void SyntheticKnownAnswerAndOffFrameInterpolation()
    {
        var clip = new MotionClip(Fixture());
        var left = clip.Joints.ToList().FindIndex(j => j.Id == "left_hand");
        var right = clip.Joints.ToList().FindIndex(j => j.Id == "right_hand");
        Near(clip.GlobalPositions(0)[left], new(.71f, 1.42f, 0));
        // Shoulder + upper-arm attachment = (.18, 1.42, 0).
        // Rotating the remaining .28 + .25 m by -90 degrees gives (0,-.53,0).
        Near(clip.GlobalPositions(2)[left], new(.18f, .89f, 1));
        Near(clip.GlobalPositions(2)[right], new(-.71f, 1.42f, 1));
        const double time = 1.01; // between the 1.00 and 1.04 samples
        var angle = -Math.PI / 2 * time / 2;
        Near(clip.GlobalPositions(time)[left], new((float)(.18 + .53 * Math.Cos(angle)), (float)(1.42 + .53 * Math.Sin(angle)), (float)(time / 2)));
        Near(clip.GlobalPositions(-2)[0], new(0, .95f, 0));
        Near(clip.GlobalPositions(10)[0], new(0, .95f, 1));
    }
    [Fact] public void NoncommutingRestDeltaAndParentRotationsFollowColumnVectorFk()
    {
        var d = Fixture();
        double h = Math.Sqrt(.5);
        var joints = new[] { new Joint("root", -1, [0, 0, 0], [0, 0, h, h]), new Joint("child", 0, [1, 0, 0], [0, 0, 0, 1]), new Joint("tip", 1, [0, 1, 0], [0, 0, 0, 1]) };
        var samples = new Samples([0], [0], [[0, 0, 0]], [[[h, 0, 0, h], [0, 0, 0, 1], [0, 0, 0, 1]]], [[1, 1, 1]], [["observed", "observed", "observed"]]);
        var clip = new MotionClip(d with { Skeleton = new("custom", "", joints), Samples = samples });
        // Rz(90) * Rx(90): X -> Y, Y -> Z. Reversed multiplication fails.
        Near(clip.GlobalPositions(0)[1], new(0, 1, 0));
        Near(clip.GlobalPositions(0)[2], new(0, 1, 1));
    }
    [Fact] public void VersionsAndMalformedSamples()
    {
        var d = Fixture();
        _ = new MotionClip(d with { SchemaVersion = "motion/1.99" });
        Assert.Throws<InvalidDataException>(() => new MotionClip(d with { SchemaVersion = "motion/2.0" }));
        d.Samples.TimeS[1] = 0;
        Assert.Throws<InvalidDataException>(() => new MotionClip(d));
    }
    [Fact] public void SettingsRoundTripAndAtomicReplacement()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sablewren-tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "settings.json");
        try
        {
            var settings = new AppSettings { RepoPath = @"D:\repo with spaces", WorkerPath = "worker", BlenderPath = null, ModelPath = "model", DefaultRig = "rig", LastProject = "study.sablewren", ExportFps = 60 };
            settings.Save(path); Assert.Equal(settings, AppSettings.Load(path));
            (settings with { ExportFps = 30 }).Save(path); Assert.Equal(30, AppSettings.Load(path).ExportFps);
            Assert.Single(Directory.GetFiles(directory));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
    [Fact] public void JobWritesExplicitVersionAndAbsolutePaths()
    {
        var job = new JobDocument("test", Path.GetFullPath("video.mp4"), Path.GetFullPath("output")) { TrimStartS = .04, TrimEndS = 5.04 };
        job.Validate();
        var json = System.Text.Json.JsonSerializer.Serialize(job, ContractJson.Options);
        Assert.Contains("job/1.0", json); Assert.Contains("trim_start_s", json);
        Assert.Throws<InvalidDataException>(() => (job with { SourcePath = "relative" }).Validate());
        Assert.Throws<InvalidDataException>(() => (job with { TrimEndS = .01 }).Validate());
    }
}

using System.Text.Json;
using Sablewren.Core.Contracts;
using Sablewren.Core.Motion;
using Sablewren.Core.Settings;
using Xunit;

namespace Sablewren.Core.Tests;

public sealed class SceneTests
{
    private static MotionDocument Fixture() => ContractJson.Read<MotionDocument>(Path.Combine(AppContext.BaseDirectory, "motion_synthetic_v1.json"));

    [Fact]
    public void Job11RoundTripsOptionsAndAcceptsLegacy()
    {
        var job = new JobDocument("two", Path.GetFullPath("video"), Path.GetFullPath("output"))
        {
            SchemaVersion = "job/1.1", MaxPeople = 2,
            ActorRigs = [Path.GetFullPath("one.fbx"), Path.GetFullPath("two.fbx")],
            Prop = new() { Mode = "from_hands", Grip = "two_hand", ActorId = "a1", LengthM = 1.2 }
        };
        job.Validate();
        var json = JsonSerializer.Serialize(job, ContractJson.Options);
        var loaded = JsonSerializer.Deserialize<JobDocument>(json, ContractJson.Options)!;
        loaded.Validate();
        Assert.Equal(job.ActorRigs, loaded.ActorRigs);
        Assert.Equal(job.Prop, loaded.Prop);
        Assert.Equal(2, loaded.MaxPeople);
        (job with { SchemaVersion = "job/1.0" }).Validate();
        Assert.Throws<InvalidDataException>(() => (job with { MaxPeople = 3 }).Validate());
        Assert.Throws<InvalidDataException>(() => (job with { MaxPeople = 1 }).Validate());
        Assert.Throws<InvalidDataException>(() => (job with { Prop = new() { LengthM = double.NaN } }).Validate());
        Assert.Throws<InvalidDataException>(() => (job with { ActorRigs = ["relative.fbx"] }).Validate());
        var legacy = JsonSerializer.Deserialize<JobDocument>("""{"job_id":"old","source_path":"v","output_dir":"o"}""", ContractJson.Options)!;
        Assert.Equal(1, legacy.MaxPeople);
        Assert.Null(legacy.Prop);
    }

    [Fact]
    public void Motion11RoundTripsPropAndValidatesSampleCounts()
    {
        var original = Fixture();
        var n = original.Samples.TimeS.Length;
        var samples = new PropSamples(Enumerable.Repeat(new double[] { 2, 1, 3 }, n).ToArray(),
            Enumerable.Repeat(new double[] { 0, 0, 0, 1 }, n).ToArray(), Enumerable.Repeat(.8, n).ToArray(),
            Enumerable.Repeat("inferred", n).ToArray());
        var document = original with { SchemaVersion = "motion/1.1", Actor = new("a1", 1),
            Props = [new("prop0", "sword", "two_hand", .9, samples)] };
        var loaded = JsonSerializer.Deserialize<MotionDocument>(JsonSerializer.Serialize(document, ContractJson.Options), ContractJson.Options)!;
        _ = new MotionClip(loaded);
        Assert.Equal("a1", loaded.Actor!.ActorId);
        Assert.Equal(3, loaded.Props![0].Samples.TranslationM[0][2]);
        Assert.Throws<InvalidDataException>(() => new MotionClip(document with
        {
            Props = [document.Props[0] with { Samples = samples with { Confidence = [] } }]
        }));
        _ = new MotionClip(original);
        Assert.Null(original.Actor);
    }

    [Fact]
    public void LoadsTwoActorsGlbAndLegacyRunAndRejectsTraversal()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sablewren-scene-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var manifestPath = Path.Combine(directory, "manifest.json");
            var document = Fixture();
            foreach (var id in new[] { "a0", "a1" })
            {
                Directory.CreateDirectory(Path.Combine(directory, id));
                ContractJson.Write(Path.Combine(directory, id, "motion.json"), document with { SchemaVersion = "motion/1.1", Actor = new(id, id == "a0" ? 0 : 1) });
            }
            File.WriteAllText(Path.Combine(directory, "preview.glb"), "fixture");
            var scene = new SceneDocument("scene/1.0", [new("a0", "a0/motion.json", "YBot.fbx"), new("a1", "a1/motion.json", "Rook.fbx")], [], "preview.glb");
            ContractJson.Write(Path.Combine(directory, "scene.json"), scene);
            ContractJson.Write(manifestPath, new RunManifest("worker/1", "test", [new("scene", "scene.json", "hash")]));
            var loaded = RunScene.Load(manifestPath);
            Assert.Equal(new[] { "a0", "a1" }, loaded.Actors.Select(a => a.ActorId));
            Assert.Contains("Rook", loaded.Actors[1].DisplayName);
            Assert.Equal(Path.Combine(directory, "preview.glb"), loaded.PreviewGlbPath);
            Assert.Throws<InvalidDataException>(() => SceneDocument.ResolvePath(Path.Combine(directory, "scene.json"), "../escape.json"));
            ContractJson.Write(Path.Combine(directory, "scene.json"), scene with { Actors = [new("a1", "a0/motion.json")] });
            Assert.Throws<InvalidDataException>(() => RunScene.Load(manifestPath));
            ContractJson.Write(Path.Combine(directory, "motion.json"), document);
            ContractJson.Write(manifestPath, new RunManifest("worker/1", "old", [new("motion", "motion.json", "hash")]));
            loaded = RunScene.Load(manifestPath);
            Assert.Single(loaded.Actors);
            Assert.Null(loaded.PreviewGlbPath);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void DefaultRigUsesRepositoryMannequinAndPreservesPreference()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sablewren-default-" + Guid.NewGuid());
        var modelDirectory = Path.Combine(directory, "test_assets", "models");
        Directory.CreateDirectory(modelDirectory);
        try
        {
            var path = Path.Combine(modelDirectory, "mannequin.fbx");
            var settings = new AppSettings();
            settings.ApplyRepositoryDefaults(directory);
            Assert.Null(settings.DefaultRig);
            File.WriteAllText(path, "fixture");
            settings.ApplyRepositoryDefaults(directory);
            Assert.Equal(path, settings.DefaultRig);
            settings.DefaultRig = "chosen.fbx";
            settings.ApplyRepositoryDefaults(directory);
            Assert.Equal("chosen.fbx", settings.DefaultRig);
        }
        finally { Directory.Delete(directory, true); }
    }
}

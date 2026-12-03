using Sablewren.Core.Contracts;

namespace Sablewren.Core.Motion;

public sealed record LoadedActor(string ActorId, string DisplayName, MotionClip Clip);
public sealed record RunScene(IReadOnlyList<LoadedActor> Actors, string? PreviewGlbPath)
{
    public static RunScene Load(string manifestPath)
    {
        var manifest = RunManifest.Load(manifestPath);
        var sceneArtifact = manifest.Artifacts.FirstOrDefault(a => a.Kind == "scene");
        if (sceneArtifact is null)
        {
            var motion = manifest.Artifacts.First(a => a.Kind == "motion");
            var clip = MotionClip.Load(RunManifest.ArtifactPath(manifestPath, motion));
            return new([new(clip.Document.Actor?.ActorId ?? "a0", "Actor 1", clip)], null);
        }
        var path = RunManifest.ArtifactPath(manifestPath, sceneArtifact);
        var scene = SceneDocument.Load(path);
        var actors = scene.Actors.Select((actor, index) =>
        {
            var clip = MotionClip.Load(SceneDocument.ResolvePath(path, actor.Motion));
            if (clip.Document.Actor is { } identity && identity.ActorId != actor.ActorId)
                throw new InvalidDataException("Scene and motion actor identifiers disagree.");
            var label = string.IsNullOrWhiteSpace(actor.Rig) ? "" : $" · {Path.GetFileNameWithoutExtension(actor.Rig)}";
            return new LoadedActor(actor.ActorId, $"Actor {index + 1}{label}", clip);
        }).ToArray();
        var glb = scene.PreviewGlb is null ? null : SceneDocument.ResolvePath(path, scene.PreviewGlb);
        if (glb is not null && !File.Exists(glb)) glb = null;
        return new(actors, glb);
    }
}

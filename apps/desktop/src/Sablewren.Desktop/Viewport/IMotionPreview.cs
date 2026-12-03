using Sablewren.Core.Motion;
namespace Sablewren.Desktop.Viewport;
public interface IMotionPreview
{
 /// <summary>Milestone-1 single clip; equivalent to LoadScene(PreviewScene.Single(clip)).</summary>
 void Load(MotionClip clip);
 /// <summary>All actors (skeletons), their props, and the baked preview.glb when present.</summary>
 void LoadScene(PreviewScene scene);
 void Clear();
 void ShowTime(double seconds);
}

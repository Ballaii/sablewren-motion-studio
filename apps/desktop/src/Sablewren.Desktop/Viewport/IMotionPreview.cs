using Sablewren.Core.Motion;
namespace Sablewren.Desktop.Viewport;
public interface IMotionPreview
{
 void Load(MotionClip clip);
 void Clear();
 void ShowTime(double seconds);
}

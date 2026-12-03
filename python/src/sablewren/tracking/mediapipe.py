"""MediaPipe Tasks Pose Landmarker in CPU VIDEO mode."""

from importlib.metadata import version
from pathlib import Path

from sablewren.media import Frame, sha256


class MediaPipeTracker:
    def __init__(self, model_path: str | Path):
        import mediapipe as mp

        self.mp = mp
        self.metadata = {
            "name": "MediaPipe Pose Landmarker",
            "version": version("mediapipe"),
            "model_sha256": sha256(model_path),
            "coordinate_notes": "image: x right y down normalized; world: meters hip-centered, "
            "x image-right y down z away from camera (negative toward camera)",
            "config": {"delegate": "CPU", "running_mode": "VIDEO", "num_poses": 1},
        }
        options = mp.tasks.vision.PoseLandmarkerOptions(
            base_options=mp.tasks.BaseOptions(
                model_asset_path=str(model_path), delegate=mp.tasks.BaseOptions.Delegate.CPU
            ),
            running_mode=mp.tasks.vision.RunningMode.VIDEO,
            num_poses=1,
        )
        self.landmarker = mp.tasks.vision.PoseLandmarker.create_from_options(options)
        self.last_ms = -1

    def detect(self, frame: Frame) -> dict:
        timestamp = round(frame.time_s * 1000)
        if timestamp <= self.last_ms:
            raise ValueError("Source timestamps collide at MediaPipe millisecond precision")
        self.last_ms = timestamp
        image = self.mp.Image(image_format=self.mp.ImageFormat.SRGB, data=frame.rgb)
        result = self.landmarker.detect_for_video(image, timestamp)
        output = {
            "frame_index": frame.index,
            "pts": frame.pts,
            "time_s": frame.time_s,
            "detected": bool(result.pose_landmarks and result.pose_world_landmarks),
        }
        if output["detected"]:
            image_points = result.pose_landmarks[0]
            world_points = result.pose_world_landmarks[0]
            output.update(
                image_xyz=[[p.x, p.y, p.z] for p in image_points],
                world_xyz_m=[[p.x, p.y, p.z] for p in world_points],
                visibility=[p.visibility for p in image_points],
                presence=[p.presence for p in image_points],
            )
        return output

    def close(self) -> None:
        self.landmarker.close()

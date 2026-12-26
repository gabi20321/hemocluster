from dataclasses import dataclass
from pathlib import Path

import cv2
import numpy as np
import onnxruntime

from errors import UnprocessableFieldError

MODEL_PATH = Path(__file__).resolve().parent / "models" / "cell-detector.onnx"

# must match ml/bccd.py and ml/detector_model.py
CLASSES = ("RBC", "WBC", "PLATELET")
STRIDE = 4
INPUT_MULTIPLE = 16

# bccd was trained at this scale, so other magnifications are resized to match it
MODEL_UM_PER_PIXEL = 0.07
# chosen on the bccd validation split
SCORE_THRESHOLDS = {"RBC": 0.35, "WBC": 0.35, "PLATELET": 0.35}
MAX_OVERLAP = 0.6
# shortcut: the whole field is one input, needing about 1 gb at this size; tile it if cameras exceed this
MAX_INPUT_PIXELS = 25_000_000


@dataclass(frozen=True)
class Detection:
    label: str
    score: float
    x: int
    y: int
    width: int
    height: int

    @property
    def window(self) -> tuple[slice, slice]:
        return np.s_[self.y : self.y + self.height, self.x : self.x + self.width]


class CellDetector:
    def __init__(self, model_path: Path = MODEL_PATH) -> None:
        self._session = onnxruntime.InferenceSession(str(model_path), providers=["CPUExecutionProvider"])

    def detect(self, image: np.ndarray, um_per_pixel: float) -> list[Detection]:
        scale = um_per_pixel / MODEL_UM_PER_PIXEL
        if image.shape[0] * image.shape[1] * scale**2 > MAX_INPUT_PIXELS:
            raise UnprocessableFieldError("image is too large for its um_per_pixel")
        peaks, box = self._session.run(None, {"rgb": _to_input(image, scale)})
        height, width = image.shape[:2]
        detections: list[Detection] = []
        for index, label in enumerate(CLASSES):
            scores = peaks[0, index]
            rows, columns = np.nonzero(scores >= SCORE_THRESHOLDS[label])
            w, h, dx, dy = box[0][:, rows, columns] * STRIDE / scale
            cx, cy = columns * STRIDE / scale + dx, rows * STRIDE / scale + dy
            corners = np.stack([cx - w / 2, cy - h / 2, cx + w / 2, cy + h / 2], axis=1)
            corners = np.clip(corners, 0, [width, height, width, height]).round().astype(int)
            kept = _suppress_overlaps(corners, scores[rows, columns])
            detections += [
                Detection(label, float(score), int(x0), int(y0), int(x1 - x0), int(y1 - y0))
                for (x0, y0, x1, y1), score in kept
                if x1 > x0 and y1 > y0
            ]
        return detections


def _to_input(image: np.ndarray, scale: float) -> np.ndarray:
    if abs(scale - 1) > 0.01:
        interpolation = cv2.INTER_AREA if scale < 1 else cv2.INTER_LINEAR
        image = cv2.resize(image, None, fx=scale, fy=scale, interpolation=interpolation)
    bottom, right = (-side % INPUT_MULTIPLE for side in image.shape[:2])
    padded = cv2.copyMakeBorder(image, 0, bottom, 0, right, cv2.BORDER_REPLICATE)
    rgb = cv2.cvtColor(padded, cv2.COLOR_BGR2RGB).astype(np.float32) / 255
    return rgb.transpose(2, 0, 1)[None]


def _suppress_overlaps(corners: np.ndarray, scores: np.ndarray) -> list[tuple[np.ndarray, float]]:
    kept: list[tuple[np.ndarray, float]] = []
    for index in np.argsort(-scores):
        if all(_iou(corners[index], other) <= MAX_OVERLAP for other, _ in kept):
            kept.append((corners[index], scores[index]))
    return kept


def _iou(a: np.ndarray, b: np.ndarray) -> float:
    overlap = np.prod(np.clip(np.minimum(a[2:], b[2:]) - np.maximum(a[:2], b[:2]), 0, None))
    union = np.prod(a[2:] - a[:2]) + np.prod(b[2:] - b[:2]) - overlap
    return float(overlap / union) if union else 0.0

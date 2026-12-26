from dataclasses import dataclass

import cv2
import numpy as np

# calibrated on bccd: originals score 5.4 or more, the same images blurred score below 1.6
MIN_SHARPNESS = 4.0
MIN_BRIGHTNESS = 60.0
MAX_BRIGHTNESS = 240.0
MAX_CLIPPED_FRACTION = 0.5
# bccd fields average 17 or more, an unstained or grayscale field is close to zero
MIN_SATURATION = 8.0


@dataclass(frozen=True)
class QualityResult:
    sharpness: float
    rejection_reason: str | None


def assess_quality(image: np.ndarray) -> QualityResult:
    gray = cv2.cvtColor(image, cv2.COLOR_BGR2GRAY)
    sharpness = float(cv2.Laplacian(gray, cv2.CV_64F).var())
    return QualityResult(sharpness, _rejection_reason(image, gray, sharpness))


def _rejection_reason(image: np.ndarray, gray: np.ndarray, sharpness: float) -> str | None:
    brightness = float(gray.mean())
    clipped = float(((gray <= 5) | (gray >= 250)).mean())
    saturation = float(cv2.cvtColor(image, cv2.COLOR_BGR2HSV)[..., 1].mean())

    # exposure comes first because a black or washed-out field also looks blurry
    if brightness < MIN_BRIGHTNESS:
        return f"underexposed (brightness {brightness:.0f})"
    if brightness > MAX_BRIGHTNESS or clipped > MAX_CLIPPED_FRACTION:
        return f"overexposed or clipped (brightness {brightness:.0f})"
    if saturation < MIN_SATURATION:
        return f"poor staining (saturation {saturation:.1f})"
    if sharpness < MIN_SHARPNESS:
        return f"blurry (sharpness {sharpness:.1f})"
    return None

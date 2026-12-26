import math
from dataclasses import dataclass

import cv2
import numpy as np

from segmentation import SegmentedCell


@dataclass(frozen=True)
class Morphometry:
    area_um2: float
    circularity: float
    # nucleus area / whole cell area, bounded to 0..1 and zero for red cells
    nc_ratio: float


def measure(cell: SegmentedCell, um_per_pixel: float) -> Morphometry:
    pixels = int(cell.mask.sum())
    return Morphometry(
        area_um2=pixels * um_per_pixel**2,
        circularity=_circularity(cell.mask),
        nc_ratio=int(cell.nucleus_mask.sum()) / pixels,
    )


def _circularity(mask: np.ndarray) -> float:
    contours, _ = cv2.findContours(mask.astype(np.uint8), cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)
    contour = max(contours, key=cv2.contourArea)
    perimeter = cv2.arcLength(contour, closed=True)
    if perimeter == 0:
        return 0.0
    # pixel contours can push a tiny disk slightly above one
    return min(4 * math.pi * cv2.contourArea(contour) / perimeter**2, 1.0)

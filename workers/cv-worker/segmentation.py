from collections.abc import Sequence
from dataclasses import dataclass

import cv2
import numpy as np

from detector import Detection

# cielab offsets from the background: lower b is bluer, higher a is pinker
NUCLEUS_B_OFFSET = 28
PLATELET_B_OFFSET = 6
# pale ring-shaped red cells sit below the otsu threshold, so only go 70% of the way to it
RED_THRESHOLD_FRACTION = 0.7
# below this share of the expected ellipse the stain mask is unusable, e.g. for very pale cells
MIN_STAINED_SHARE = 0.3


@dataclass(frozen=True)
class SegmentedCell:
    detection: Detection
    # both masks cover the detection box
    mask: np.ndarray
    # empty for red cells; platelets have no nucleus, so their stained granules fill the mask
    nucleus_mask: np.ndarray


@dataclass(frozen=True)
class _StainMasks:
    nucleus: np.ndarray
    foreground: np.ndarray
    platelet: np.ndarray


def segment_cells(image: np.ndarray, detections: Sequence[Detection]) -> list[SegmentedCell]:
    # a red cell cut by the image edge would distort the size distribution
    detections = [cell for cell in detections if cell.label != "RBC" or not _touches_edge(cell, image.shape)]
    if not detections:
        return []
    stains = _stain_masks(cv2.medianBlur(image, 5))
    owners = _assign_pixels(detections, image.shape[:2])
    return [_segment(cell, owners == index, stains) for index, cell in enumerate(detections, start=1)]


def _segment(cell: Detection, owned: np.ndarray, stains: _StainMasks) -> SegmentedCell:
    window = cell.window
    region = owned[window]
    stain = stains.platelet if cell.label == "PLATELET" else stains.foreground
    mask = _solid_shape(region & stain[window]) & region
    if mask.sum() < MIN_STAINED_SHARE * region.sum() or not mask.any():
        mask = region if region.any() else _ellipse_distance(cell) <= 1

    if cell.label == "RBC":
        nucleus = np.zeros_like(mask)
    elif cell.label == "PLATELET":
        nucleus = mask
    else:
        nucleus = mask & stains.nucleus[window]
    return SegmentedCell(cell, mask, nucleus)


def _assign_pixels(detections: Sequence[Detection], shape: tuple[int, int]) -> np.ndarray:
    """give each pixel to the cell whose ellipse it is deepest inside, so overlaps are split"""
    best = np.full(shape, 1.0, np.float32)
    owners = np.zeros(shape, np.int32)
    for index, cell in enumerate(detections, start=1):
        window = cell.window
        distance = _ellipse_distance(cell)
        closer = distance < best[window]
        best[window][closer] = distance[closer]
        owners[window][closer] = index
    return owners


def _ellipse_distance(cell: Detection) -> np.ndarray:
    """0 at the center of the box, 1 on the ellipse that touches its sides"""
    rows, columns = np.ogrid[: cell.height, : cell.width]
    x = (columns + 0.5) / cell.width * 2 - 1
    y = (rows + 0.5) / cell.height * 2 - 1
    return (x**2 + y**2).astype(np.float32)


def _stain_masks(smooth: np.ndarray) -> _StainMasks:
    lab = cv2.cvtColor(smooth, cv2.COLOR_BGR2LAB)
    a = lab[..., 1]
    b = lab[..., 2].astype(np.int16)

    threshold = _otsu(a)
    background_b = np.median(b[a <= threshold])
    nucleus = b < background_b - NUCLEUS_B_OFFSET

    # nuclei dominate the histogram, so the red cell threshold must ignore them
    without_nuclei = a[~_dilate(nucleus, 5)]
    if without_nuclei.size:
        threshold = _otsu(without_nuclei)
    background_a = np.median(a[a <= threshold])

    stained = a > background_a + (threshold - background_a) * RED_THRESHOLD_FRACTION
    return _StainMasks(nucleus, stained | nucleus, b < background_b - PLATELET_B_OFFSET)


def _largest_part(mask: np.ndarray) -> np.ndarray:
    count, labels, stats, _ = cv2.connectedComponentsWithStats(mask.astype(np.uint8))
    return labels == 1 + np.argmax(stats[1:, cv2.CC_STAT_AREA]) if count > 1 else mask


def _solid_shape(mask: np.ndarray) -> np.ndarray:
    # pale rims leave gaps that open the center to the background; close them before filling
    side = min(mask.shape)
    closing, opening = _disk(max(round(side * 0.15), 1)), _disk(max(round(side * 0.05), 1))
    margin = closing.shape[0]
    padded = cv2.copyMakeBorder(mask.astype(np.uint8), margin, margin, margin, margin, cv2.BORDER_CONSTANT)
    closed = _fill_holes(cv2.morphologyEx(padded, cv2.MORPH_CLOSE, closing))
    smooth = cv2.morphologyEx(closed.astype(np.uint8), cv2.MORPH_OPEN, opening)
    return _largest_part(smooth[margin:-margin, margin:-margin].astype(bool))


def _fill_holes(mask: np.ndarray) -> np.ndarray:
    # the pale center of a red cell belongs to the cell
    contours, _ = cv2.findContours(mask.astype(np.uint8), cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)
    filled = np.zeros(mask.shape, np.uint8)
    cv2.drawContours(filled, contours, -1, 1, cv2.FILLED)
    return filled.astype(bool)


def _touches_edge(cell: Detection, shape: tuple[int, ...]) -> bool:
    return cell.x <= 1 or cell.y <= 1 or cell.x + cell.width >= shape[1] - 1 or cell.y + cell.height >= shape[0] - 1


def _otsu(channel: np.ndarray) -> float:
    threshold, _ = cv2.threshold(channel, 0, 255, cv2.THRESH_BINARY | cv2.THRESH_OTSU)
    # a uniform channel yields zero, which would leave no background to compare against
    return max(threshold, float(channel.min()))


def _dilate(mask: np.ndarray, radius: int) -> np.ndarray:
    return cv2.dilate(mask.astype(np.uint8), _disk(radius)).astype(bool)


def _disk(radius: int) -> np.ndarray:
    return cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * radius + 1, 2 * radius + 1))

import cv2
import numpy as np

# the bccd background, so corrected images also keep the colors the detector was trained on
REFERENCE_BACKGROUND = (200.0, 212.0, 205.0)
CELL_INPUT_SIZE = 128


def balance_background(image: np.ndarray) -> np.ndarray:
    """remove the color cast of a microscope by mapping its empty background to a fixed color"""
    green = image[..., 1]
    low, high = np.percentile(green, (80, 95))
    background = image[(green >= low) & (green <= high)].mean(axis=0)
    gain = np.array(REFERENCE_BACKGROUND) / np.maximum(background, 1)
    return np.clip(image * gain, 0, 255).astype(np.uint8)


def to_square(crop: np.ndarray, size: int = CELL_INPUT_SIZE) -> np.ndarray:
    """fit the crop into a square without stretching, because cell shape carries information"""
    height, width = crop.shape[:2]
    scale = size / max(height, width)
    new_size = max(round(width * scale), 1), max(round(height * scale), 1)
    resized = cv2.resize(crop, new_size, interpolation=cv2.INTER_AREA if scale < 1 else cv2.INTER_LINEAR)
    top, left = (size - new_size[1]) // 2, (size - new_size[0]) // 2
    square = np.full((size, size, 3), REFERENCE_BACKGROUND, np.uint8)
    square[top : top + new_size[1], left : left + new_size[0]] = resized
    return square

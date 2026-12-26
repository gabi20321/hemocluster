
import hashlib
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

WORKER_DIR = Path(__file__).resolve().parent.parent / "workers" / "cv-worker"
sys.path.insert(0, str(WORKER_DIR))

import config  # noqa: F401  sets opencv limits before cv2 loads
import cv2
import numpy as np

import detector as detector_module
from preprocessing import balance_background, to_square
from embedder import CLASSES

_FOLDERS = {
    "neutrophil": "NEUTROPHIL",
    "eosinophil": "EOSINOPHIL",
    "basophil": "BASOPHIL",
    "lymphocyte": "LYMPHOCYTE",
    "monocyte": "MONOCYTE",
    "ig": "IMMATURE_GRANULOCYTE",
    "erythroblast": "ERYTHROBLAST",
    "platelet": "PLATELET",
}
_PLATELET_BOX = 80


def load_crops(root: Path, cache: Path) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """return crops, class indices and splits (0 train, 1 val, 2 test)"""
    if not cache.exists():
        _build(root, cache)
    data = np.load(cache)
    return data["crops"], data["labels"], data["splits"]


def _build(root: Path, cache: Path) -> None:
    # every pbc image has a cell in its center, so weak detections there are still trustworthy
    detector_module.SCORE_THRESHOLDS = dict.fromkeys(detector_module.CLASSES, 0.1)
    detector = detector_module.CellDetector()
    files = _unique_files(root)
    print(f"cropping {len(files)} images", flush=True)
    with ThreadPoolExecutor(3) as pool:
        found = list(pool.map(lambda item: _crop(detector, *item), files))
    rows = [row for rows in found for row in rows]
    print(f"kept {len(rows)} crops, {sum(not rows for rows in found)} images had no usable cell", flush=True)
    crops, labels, splits = (np.stack(column) for column in zip(*rows))
    np.savez(cache, crops=crops, labels=labels, splits=splits)


def _unique_files(root: Path) -> list[tuple[Path, str, int]]:
    by_content: dict[str, list[tuple[Path, str]]] = {}
    for folder, label in _FOLDERS.items():
        for path in sorted((root / folder).glob("[!.]*.jpg")):
            digest = hashlib.sha256(cv2.imread(str(path)).tobytes()).hexdigest()
            by_content.setdefault(digest, []).append((path, label))
    unique = []
    for digest, copies in by_content.items():
        # identical pictures with different labels cannot both be right
        if len({label for _, label in copies}) == 1:
            bucket = int(digest[:8], 16) % 100
            unique.append((*copies[0], 0 if bucket < 70 else 1 if bucket < 85 else 2))
    return unique


def _crop(detector, path: Path, label: str, split: int) -> list[tuple[np.ndarray, int, int]]:
    image = balance_background(cv2.imread(str(path)))
    middle_y, middle_x = image.shape[0] / 2, image.shape[1] / 2
    detections = detector.detect(image, detector_module.MODEL_UM_PER_PIXEL)
    central = [
        cell
        for cell in detections
        if cell.label != "RBC"
        and abs(cell.x + cell.width / 2 - middle_x) < 40
        and abs(cell.y + cell.height / 2 - middle_y) < 40
    ]
    rows = []
    if central:
        window = max(central, key=lambda cell: cell.score).window
        rows.append((to_square(image[window]), CLASSES.index(label), split))
    elif label == "PLATELET":
        top, left = int(middle_y - _PLATELET_BOX / 2), int(middle_x - _PLATELET_BOX / 2)
        crop = image[top : top + _PLATELET_BOX, left : left + _PLATELET_BOX]
        rows.append((to_square(crop), CLASSES.index(label), split))

    # pbc has no red cell class, but every image shows some; a few give them a place in the embedding
    red = [cell for cell in detections if cell.label == "RBC" and cell.score > 0.5]
    if red and path.stem[-1] in "05":
        rows.append((to_square(image[red[0].window]), CLASSES.index("RBC"), split))
    return rows

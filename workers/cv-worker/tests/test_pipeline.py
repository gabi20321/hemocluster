import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))

# worker comes before cv2 so the test sees the same import order as production
from worker import analyze_cells

import cv2
import numpy as np

from detector import CellDetector, Detection
from preprocessing import CELL_INPUT_SIZE, REFERENCE_BACKGROUND, balance_background, to_square
from embedder import EMBEDDING_SIZE, WHITE_CLASSES, OnnxCellEmbedder
from errors import UnprocessableFieldError
from image_loader import load_image
from quality_gate import assess_quality

UM_PER_PIXEL = 0.07
BACKGROUND, RED, CYTOPLASM, NUCLEUS = (200, 212, 205), (135, 140, 185), (205, 180, 205), (190, 60, 105)


def synthetic_field() -> np.ndarray:
    """two overlapping red cells, one red cell cut by the edge and one white cell"""
    image = np.full((480, 640, 3), BACKGROUND, np.uint8)
    for center in ((150, 150), (230, 150), (0, 400)):
        cv2.circle(image, center, 50, RED, -1)
    cv2.circle(image, (450, 300), 90, CYTOPLASM, -1)
    cv2.circle(image, (450, 300), 55, NUCLEUS, -1)
    noise = np.random.default_rng(0).normal(0, 3, image.shape)
    return np.clip(image + noise, 0, 255).astype(np.uint8)


class FixedDetector:
    """stands in for the model, so measurements are checked against known shapes"""

    def __init__(self, *detections: Detection) -> None:
        self.detections = detections

    def detect(self, image: np.ndarray, um_per_pixel: float) -> list[Detection]:
        return list(self.detections)


class StoredImages:
    """stands in for object storage"""

    def __init__(self, files: dict[str, bytes]) -> None:
        self.read = files.get


class PipelineTests(unittest.TestCase):
    def test_measures_known_shapes(self) -> None:
        detector = FixedDetector(
            Detection("RBC", 0.9, 98, 98, 104, 104),
            Detection("RBC", 0.8, 178, 98, 104, 104),
            Detection("RBC", 0.8, 0, 348, 52, 104),
            Detection("WBC", 0.9, 358, 208, 184, 184),
        )
        cells = analyze_cells(synthetic_field(), UM_PER_PIXEL, detector, OnnxCellEmbedder())

        # the red cell cut by the edge is dropped
        self.assertEqual([cell.predicted_class for cell in cells[:2]], ["RBC", "RBC"])
        self.assertEqual(len(cells), 3)
        self.assertIn(cells[2].predicted_class, WHITE_CLASSES)
        for cell in cells[:2]:
            self.assertAlmostEqual(cell.area_um2, 36, delta=5)
            self.assertEqual(cell.nc_ratio, 0)
        self.assertAlmostEqual(cells[2].area_um2, 125, delta=13)
        self.assertAlmostEqual(cells[2].nc_ratio, (55 / 90) ** 2, delta=0.05)
        self.assertGreater(cells[2].circularity, 0.8)
        for cell in cells:
            self.assertEqual(cell.embedding.shape, (EMBEDDING_SIZE,))
            self.assertAlmostEqual(float(np.linalg.norm(cell.embedding)), 1, places=5)

    def test_real_model_handles_empty_and_rescaled_fields(self) -> None:
        detector = CellDetector()
        empty = np.full((481, 643, 3), BACKGROUND, np.uint8)
        self.assertEqual(analyze_cells(empty, UM_PER_PIXEL, detector, OnnxCellEmbedder()), [])

        field = synthetic_field()
        half = cv2.resize(field, None, fx=0.5, fy=0.5, interpolation=cv2.INTER_AREA)
        for image, scale in ((field, 1), (half, 2)):
            white = [cell for cell in detector.detect(image, UM_PER_PIXEL * scale) if cell.label == "WBC"]
            self.assertEqual(len(white), 1)
            self.assertAlmostEqual((white[0].x + white[0].width / 2) * scale, 450, delta=12)

        with self.assertRaises(UnprocessableFieldError):
            detector.detect(np.zeros((3000, 3000, 3), np.uint8), 1.0)

    def test_color_cast_is_removed_and_shape_is_kept(self) -> None:
        field = synthetic_field()
        yellow = np.clip(field * np.array([0.8, 1.0, 1.15]), 0, 255).astype(np.uint8)
        background = balance_background(yellow)[5:60, 300:600].reshape(-1, 3).mean(0)
        self.assertLess(np.abs(background - REFERENCE_BACKGROUND).max(), 5)

        square = to_square(np.zeros((40, 80, 3), np.uint8))
        self.assertEqual(square.shape, (CELL_INPUT_SIZE, CELL_INPUT_SIZE, 3))
        self.assertEqual(int((square[..., 0] == 0).sum()), CELL_INPUT_SIZE * CELL_INPUT_SIZE // 2)

    def test_quality_gate_names_the_problem(self) -> None:
        field = synthetic_field()
        gray = cv2.cvtColor(cv2.cvtColor(field, cv2.COLOR_BGR2GRAY), cv2.COLOR_GRAY2BGR)
        self.assertIsNone(assess_quality(field).rejection_reason)
        for image, reason in (
            (cv2.GaussianBlur(field, (0, 0), 6), "blurry"),
            (gray, "poor staining"),
            (field // 6, "underexposed"),
            (np.full_like(field, 255), "overexposed"),
        ):
            self.assertIn(reason, assess_quality(image).rejection_reason or "")

    def test_loader_rejects_unusable_files(self) -> None:
        images = StoredImages(
            {
                "good.png": cv2.imencode(".png", synthetic_field())[1].tobytes(),
                "empty.png": b"",
                "broken.jpg": b"\xff\xd8\xffnot an image",
                "huge.png": cv2.imencode(".png", np.zeros((8000, 8000), np.uint8))[1].tobytes(),
            }
        )
        self.assertEqual(load_image(images, "good.png").shape, (480, 640, 3))
        for key in ("missing.jpg", "empty.png", "broken.jpg", "huge.png"):
            with self.subTest(key), self.assertRaises(UnprocessableFieldError):
                load_image(images, key)


if __name__ == "__main__":
    unittest.main()

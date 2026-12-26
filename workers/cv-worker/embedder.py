from collections.abc import Sequence
from dataclasses import dataclass
from typing import Protocol

import cv2
import numpy as np

from morphometry import Morphometry

EMBEDDING_SIZE = 512


@dataclass(frozen=True)
class CellCrop:
    image: np.ndarray
    mask: np.ndarray
    detected_class: str
    detection_score: float
    morphometry: Morphometry


@dataclass(frozen=True)
class CellPrediction:
    predicted_class: str
    confidence: float
    embedding: np.ndarray


class CellEmbedder(Protocol):
    model_version: str

    def predict(self, crops: Sequence[CellCrop]) -> list[CellPrediction]:
        #return one prediction per crop, with unit-length embeddings of EMBEDDING_SIZE"""
        ...


class BaselineHistogramEmbedder:
    #placeholder until the classifier exists: detector class plus a color histogram"""

    model_version = "detector-v1+baseline-lab-hist-v1"

    def predict(self, crops: Sequence[CellCrop]) -> list[CellPrediction]:
        return [
            CellPrediction(crop.detected_class, crop.detection_score, self._embed(crop))
            for crop in crops
        ]

    @staticmethod
    def _embed(crop: CellCrop) -> np.ndarray:
        lab = cv2.cvtColor(crop.image, cv2.COLOR_BGR2LAB)
        # blood stains only span the middle of the a and b axes; clip so no pixel is lost
        lab[..., 1:] = np.clip(lab[..., 1:], 80, 191)
        histogram = cv2.calcHist(
            [lab], [0, 1, 2], crop.mask.astype(np.uint8), [8, 8, 8], [0, 256, 80, 192, 80, 192]
        )
        # square root stops one dominant color from hiding smaller differences
        vector = np.sqrt(histogram.ravel())
        return vector / np.linalg.norm(vector)

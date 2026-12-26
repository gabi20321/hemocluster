from collections.abc import Sequence
from dataclasses import dataclass
from pathlib import Path
from typing import Protocol

import numpy as np
import onnxruntime

from morphometry import Morphometry
from preprocessing import to_square

MODEL_PATH = Path(__file__).resolve().parent / "models" / "cell-classifier.onnx"
EMBEDDING_SIZE = 512
BATCH_SIZE = 32

# the order is the output order of the model, and training imports it from here
WHITE_CLASSES = (
    "NEUTROPHIL", "EOSINOPHIL", "BASOPHIL", "LYMPHOCYTE", "MONOCYTE", "IMMATURE_GRANULOCYTE", "ERYTHROBLAST",
)
CLASSES = (*WHITE_CLASSES, "PLATELET", "RBC")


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


class OnnxCellEmbedder:
    # the detector already separates red cells and platelets, so only white cells are renamed
    model_version = "detector-v1+resnet18-pbc-v1"

    def __init__(self, model_path: Path = MODEL_PATH) -> None:
        self._session = onnxruntime.InferenceSession(str(model_path), providers=["CPUExecutionProvider"])

    def predict(self, crops: Sequence[CellCrop]) -> list[CellPrediction]:
        predictions: list[CellPrediction] = []
        # batches keep memory flat on crowded fields
        for start in range(0, len(crops), BATCH_SIZE):
            batch = crops[start : start + BATCH_SIZE]
            logits, embeddings = self._session.run(None, {"rgb": _to_input(batch)})
            predictions += [_predict_one(*cell) for cell in zip(batch, logits, embeddings)]
        return predictions


def _predict_one(crop: CellCrop, logits: np.ndarray, embedding: np.ndarray) -> CellPrediction:
    if crop.detected_class != "WBC":
        return CellPrediction(crop.detected_class, crop.detection_score, embedding)
    white = logits[: len(WHITE_CLASSES)]
    probabilities = np.exp(white - white.max())
    probabilities /= probabilities.sum()
    best = int(probabilities.argmax())
    return CellPrediction(WHITE_CLASSES[best], float(probabilities[best]), embedding)


def _to_input(crops: Sequence[CellCrop]) -> np.ndarray:
    squares = np.stack([to_square(crop.image) for crop in crops])
    return squares[..., ::-1].transpose(0, 3, 1, 2).astype(np.float32) / 255

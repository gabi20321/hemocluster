# score the worker's exported models on bccd at different cutoffs.

# python ml/evaluate.py --bccd data/raw/bccd --split val
# choose cutoffs on val; use test only to confirm a choice that is already made.

import argparse
from pathlib import Path

# pbc comes first because it sets up the import path of the worker modules
from pbc import balance_background

import numpy as np

import detector as detector_module
from bccd import Sample, load_split
from bccd_types import read_types
from embedder import WHITE_CLASSES, CellCrop, OnnxCellEmbedder

CUTOFFS = (0.35, 0.4, 0.45, 0.5, 0.55, 0.6, 0.65, 0.7, 0.75, 0.8)
CONFIDENCES = (0.0, 0.5, 0.6, 0.7, 0.8, 0.9)
# a few pixels of error already ruin the overlap of a box as small as a platelet
MIN_IOU = {"RBC": 0.5, "WBC": 0.5, "PLATELET": 0.3}


def match(found: np.ndarray, truth: np.ndarray, min_iou: float) -> np.ndarray:
    """return the matched truth index per box, or -1; found must be sorted by falling score"""
    matched = np.full(len(found), -1)
    for row, box in enumerate(found):
        overlaps = [0.0 if index in matched else detector_module._iou(box, other) for index, other in enumerate(truth)]
        if overlaps and max(overlaps) >= min_iou:
            matched[row] = int(np.argmax(overlaps))
    return matched


def touches_edge(boxes: np.ndarray, shape: tuple[int, ...]) -> np.ndarray:
    height, width = shape[:2]
    return (boxes[:, :2] <= 1).any(1) | (boxes[:, 2] >= width - 1) | (boxes[:, 3] >= height - 1)


def score_detections(samples: list[Sample], detections: list[list], label: str) -> tuple[np.ndarray, np.ndarray, int]:
    """return scores, whether each detection is correct, and the number of labelled cells"""
    scores, correct, total = [], [], 0
    for sample, cells in zip(samples, detections):
        cells = sorted((cell for cell in cells if cell.label == label), key=lambda cell: -cell.score)
        found = np.array([(c.x, c.y, c.x + c.width, c.y + c.height) for c in cells], float).reshape(-1, 4)
        truth = sample.boxes[sample.labels == detector_module.CLASSES.index(label)]
        matched = match(found, truth, MIN_IOU[label])
        # the worker drops red cells cut by the image edge, so they count neither for nor against it
        skip = touches_edge(truth, sample.image.shape) if label == "RBC" else np.zeros(len(truth), bool)
        keep = ~touches_edge(found, sample.image.shape) if label == "RBC" else np.ones(len(found), bool)
        keep &= ~np.array([index >= 0 and skip[index] for index in matched], bool)
        scores += [cell.score for cell, kept in zip(cells, keep) if kept]
        correct += (matched[keep] >= 0).tolist()
        total += int((~skip).sum())
    return np.array(scores), np.array(correct, bool), total


def classify_white_cells(samples: list[Sample], detections: list[list], types: dict[int, str]) -> list[tuple]:
    """return true type, predicted type and confidence for each found white cell of known type"""
    embedder, rows = OnnxCellEmbedder(), []
    for sample, cells in zip(samples, detections):
        truth = sample.boxes[sample.labels == detector_module.CLASSES.index("WBC")]
        cell_type = types.get(int(sample.name.removeprefix("BloodImage_")))
        # with several white cells it is unknown which one the type belongs to
        if cell_type not in WHITE_CLASSES or len(truth) != 1:
            continue
        whites = sorted((cell for cell in cells if cell.label == "WBC"), key=lambda cell: -cell.score)
        found = np.array([(c.x, c.y, c.x + c.width, c.y + c.height) for c in whites], float).reshape(-1, 4)
        balanced = balance_background(sample.image)
        for cell, index in zip(whites, match(found, truth, MIN_IOU["WBC"])):
            if index >= 0:
                # the classifier only reads the image, so mask and morphometry stay empty
                crop = CellCrop(balanced[cell.window], None, "WBC", cell.score, None)
                prediction = embedder.predict([crop])[0]
                rows.append((cell_type, prediction.predicted_class, prediction.confidence))
    return rows


def ratio(part: int, whole: int) -> str:
    return f"{part / whole:6.1%} ({part}/{whole})" if whole else "     -"


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--bccd", type=Path, required=True)
    parser.add_argument("--split", choices=("val", "test"), default="val")
    arguments = parser.parse_args()

    samples = load_split(arguments.bccd / "BCCD", arguments.split)
    # overlaps are removed from the highest score down, so filtering later equals running at each cutoff
    detector_module.SCORE_THRESHOLDS = dict.fromkeys(detector_module.CLASSES, min(CUTOFFS))
    detector = detector_module.CellDetector()
    detections = [detector.detect(sample.image, detector_module.MODEL_UM_PER_PIXEL) for sample in samples]

    print(f"{len(samples)} {arguments.split} images")
    for label in detector_module.CLASSES:
        scores, correct, total = score_detections(samples, detections, label)
        print(f"\n{label}\ncutoff  precision            recall")
        for cutoff in CUTOFFS:
            kept = scores >= cutoff
            hits = int(correct[kept].sum())
            print(f"{cutoff:.2f}    {ratio(hits, int(kept.sum())):20} {ratio(hits, total)}")

    rows = classify_white_cells(samples, detections, read_types(arguments.bccd / "labels.csv"))
    print("\nwhite cell type\ntype                   precision            recall")
    for name in sorted({row[0] for row in rows} | {row[1] for row in rows}):
        hits = sum(true == predicted == name for true, predicted, _ in rows)
        called, actual = sum(row[1] == name for row in rows), sum(row[0] == name for row in rows)
        print(f"{name:22} {ratio(hits, called):20} {ratio(hits, actual)}")
    print("\nconfidence  correct when accepted  accepted without review")
    for confidence in CONFIDENCES:
        accepted = [row for row in rows if row[2] >= confidence]
        hits = sum(true == predicted for true, predicted, _ in accepted)
        print(f"{confidence:.1f}         {ratio(hits, len(accepted)):22} {ratio(len(accepted), len(rows))}")


if __name__ == "__main__":
    main()

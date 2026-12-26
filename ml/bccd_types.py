#white cell types for bccd, which itself only says "WBC".

#labels.csv comes from https://github.com/dhruvp/wbc-classification and uses the bccd image numbers.

import csv
from pathlib import Path

# pbc comes first because it sets up the import path of the worker modules
from pbc import CLASSES, balance_background, to_square

import numpy as np

from bccd import load_split

_WHITE = 1


def load_typed_cells(root: Path, labels_file: Path, split: str) -> tuple[np.ndarray, np.ndarray]:
    types = _read_types(labels_file)
    crops, labels = [], []
    for sample in load_split(root, split):
        boxes = sample.boxes[sample.labels == _WHITE].astype(int)
        cell_type = types.get(int(sample.name.removeprefix("BloodImage_")))
        # with several white cells it is unknown which one the type belongs to
        if cell_type in CLASSES and len(boxes) == 1:
            x0, y0, x1, y1 = boxes[0]
            crops.append(to_square(balance_background(sample.image)[y0:y1, x0:x1]))
            labels.append(CLASSES.index(cell_type))
    return np.stack(crops), np.array(labels)


def _read_types(labels_file: Path) -> dict[int, str]:
    with labels_file.open(newline="") as file:
        return {int(row["Image"]): row["Category"].strip() for row in csv.DictReader(file) if row["Image"]}

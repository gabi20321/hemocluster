import xml.etree.ElementTree as ET
from dataclasses import dataclass
from pathlib import Path

import cv2
import numpy as np

CLASSES = ("RBC", "WBC", "PLATELET")
_LABELS = {"RBC": 0, "WBC": 1, "Platelets": 2}


@dataclass(frozen=True)
class Sample:
    name: str
    image: np.ndarray
    # x0, y0, x1, y1
    boxes: np.ndarray
    labels: np.ndarray


def load_split(root: Path, split: str) -> list[Sample]:
    names = (root / "ImageSets" / "Main" / f"{split}.txt").read_text().split()
    return [_load(root, name) for name in names]


def _load(root: Path, name: str) -> Sample:
    data = np.fromfile(root / "JPEGImages" / f"{name}.jpg", np.uint8)
    boxes, labels = [], []
    for item in ET.parse(root / "Annotations" / f"{name}.xml").iter("object"):
        x0, y0, x1, y1 = (float(item.findtext(f"bndbox/{key}")) for key in ("xmin", "ymin", "xmax", "ymax"))
        # a few bccd labels have no area
        if x1 - x0 < 3 or y1 - y0 < 3:
            continue
        boxes.append((x0, y0, x1, y1))
        labels.append(_LABELS[item.findtext("name")])
    return Sample(
        name,
        cv2.imdecode(data, cv2.IMREAD_COLOR),
        np.array(boxes, np.float32).reshape(-1, 4),
        np.array(labels, np.int64),
    )

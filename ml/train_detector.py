"""train the cell detector on the bccd train split and export it to onnx.

python ml/train_detector.py --data data/raw/bccd/BCCD --output workers/cv-worker/models/cell-detector.onnx
"""

import argparse
import copy
import math
from pathlib import Path

import cv2
import numpy as np
import torch
from torch.nn import functional as F
from torch.utils.data import DataLoader, Dataset

from bccd import CLASSES, Sample, load_split
from detector_model import STRIDE, CellDetector, ExportWrapper

HEIGHT, WIDTH = 480, 640


class AugmentedFields(Dataset):
    def __init__(self, samples: list[Sample], repeats: int) -> None:
        self.samples = samples
        self.repeats = repeats

    def __len__(self) -> int:
        return len(self.samples) * self.repeats

    def __getitem__(self, index: int):
        sample = self.samples[index % len(self.samples)]
        rng = np.random.default_rng(torch.randint(2**31, (1,)).item())
        image, boxes = _random_view(sample, rng)
        image = _random_stain(image, rng)
        visible, labels = _clip(boxes, sample.labels)
        tensor = torch.from_numpy(image[..., ::-1].copy()).permute(2, 0, 1)
        return tensor, *encode_targets(visible, labels)


def _random_view(sample: Sample, rng: np.random.Generator) -> tuple[np.ndarray, np.ndarray]:
    scale = rng.uniform(0.8, 1.25)
    flip_x, flip_y = rng.choice([-1, 1], 2)
    shift = rng.uniform(-0.15, 0.15, 2) * (WIDTH, HEIGHT)
    matrix = np.array(
        [
            [scale * flip_x, 0, WIDTH / 2 * (1 - scale * flip_x) + shift[0]],
            [0, scale * flip_y, HEIGHT / 2 * (1 - scale * flip_y) + shift[1]],
        ]
    )
    # padding with the bright background avoids teaching the model artificial black borders
    border = np.percentile(sample.image.reshape(-1, 3), 80, axis=0).tolist()
    image = cv2.warpAffine(sample.image, matrix, (WIDTH, HEIGHT), borderValue=border)
    corners = sample.boxes.reshape(-1, 2, 2) * matrix[[0, 1], [0, 1]] + matrix[:, 2]
    return image, np.concatenate([corners.min(1), corners.max(1)], axis=1)


def _random_stain(image: np.ndarray, rng: np.random.Generator) -> np.ndarray:
    # stain batch, white balance and focus differ between microscopes
    colored = image.astype(np.float32) * rng.uniform(0.88, 1.12, 3) + rng.uniform(-12, 12)
    colored = np.clip(colored, 0, 255).astype(np.uint8)
    return cv2.GaussianBlur(colored, (0, 0), rng.uniform(0.5, 1.5)) if rng.random() < 0.3 else colored


def _clip(boxes: np.ndarray, labels: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    area = np.prod(boxes[:, 2:] - boxes[:, :2], axis=1)
    clipped = np.clip(boxes, 0, [WIDTH, HEIGHT, WIDTH, HEIGHT])
    keep = np.prod(clipped[:, 2:] - clipped[:, :2], axis=1) > 0.3 * area
    return clipped[keep], labels[keep]


def encode_targets(boxes: np.ndarray, labels: np.ndarray):
    rows, columns = HEIGHT // STRIDE, WIDTH // STRIDE
    heatmap = np.zeros((len(CLASSES), rows, columns), np.float32)
    box = np.zeros((4, rows, columns), np.float32)
    mask = np.zeros((1, rows, columns), np.float32)
    ys, xs = np.ogrid[:rows, :columns]
    for (x0, y0, x1, y1), label in zip(boxes / STRIDE, labels):
        cx, cy, w, h = (x0 + x1) / 2, (y0 + y1) / 2, x1 - x0, y1 - y0
        column, row = min(int(cx), columns - 1), min(int(cy), rows - 1)
        sigma_x, sigma_y = max(w * 0.09, 0.7), max(h * 0.09, 0.7)
        spot = np.exp(-((xs - column) ** 2 / (2 * sigma_x**2) + (ys - row) ** 2 / (2 * sigma_y**2)))
        np.maximum(heatmap[label], spot, out=heatmap[label])
        # also supervise neighbours of the center, since a predicted peak may be one step off
        for r in range(max(row - 1, 0), min(row + 2, rows)):
            for c in range(max(column - 1, 0), min(column + 2, columns)):
                box[:, r, c] = w, h, cx - c, cy - r
                mask[0, r, c] = 1
    return torch.from_numpy(heatmap), torch.from_numpy(box), torch.from_numpy(mask)


def detection_loss(logits, box, heatmap, box_target, mask) -> torch.Tensor:
    logits, box = logits.float(), box.float()
    probability = logits.sigmoid()
    positive = heatmap.eq(1).float()
    # penalty-reduced focal loss: pixels near a center are only mildly wrong
    focal = positive * (1 - probability) ** 2 * F.logsigmoid(logits)
    focal = focal + (1 - positive) * (1 - heatmap) ** 4 * probability**2 * F.logsigmoid(-logits)
    size_error = (F.l1_loss(box, box_target, reduction="none") * mask).sum() / (4 * mask.sum()).clamp(min=1)
    return -focal.sum() / positive.sum().clamp(min=1) + 0.4 * size_error


def train(samples: list[Sample], epochs: int, device: torch.device) -> CellDetector:
    batch = 8
    loader = DataLoader(
        AugmentedFields(samples, repeats=2), batch, shuffle=True, drop_last=True,
        num_workers=4, persistent_workers=True, pin_memory=True,
    )
    model = CellDetector().to(device)
    average = copy.deepcopy(model).eval()
    optimizer = torch.optim.AdamW(model.parameters(), weight_decay=1e-3)
    schedule = torch.optim.lr_scheduler.OneCycleLR(optimizer, 1e-3, epochs * len(loader), pct_start=0.15)
    scaler = torch.amp.GradScaler(device.type)
    for epoch in range(epochs):
        model.train()
        total = 0.0
        for images, *targets in loader:
            images = images.to(device, non_blocking=True).float() / 255
            targets = [target.to(device, non_blocking=True) for target in targets]
            with torch.autocast(device.type):
                outputs = model(images)
            loss = detection_loss(*outputs, *targets)
            optimizer.zero_grad()
            scaler.scale(loss).backward()
            scaler.step(optimizer)
            scaler.update()
            schedule.step()
            _update_average(average, model)
            total += loss.item()
        print(f"epoch {epoch + 1}/{epochs} loss {total / len(loader):.3f}", flush=True)
    return average


@torch.no_grad()
def _update_average(average: CellDetector, model: CellDetector, decay: float = 0.995) -> None:
    # averaged weights are steadier than the last step on a dataset this small
    for kept, new in zip(average.state_dict().values(), model.state_dict().values()):
        if kept.is_floating_point():
            kept.lerp_(new, 1 - decay)
        else:
            kept.copy_(new)


def export(model: CellDetector, output: Path) -> None:
    output.parent.mkdir(parents=True, exist_ok=True)
    wrapper = ExportWrapper(model.cpu()).eval()
    example = torch.zeros(1, 3, HEIGHT, WIDTH)
    torch.onnx.export(
        wrapper, (example,), str(output), input_names=["rgb"], output_names=["peaks", "box"],
        dynamic_axes={"rgb": {2: "height", 3: "width"}}, opset_version=17, dynamo=False,
    )


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--epochs", type=int, default=40)
    arguments = parser.parse_args()

    torch.manual_seed(0)
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    # val picks thresholds and test is only for the final score, so neither is trained on
    model = train(load_split(arguments.data, "train"), arguments.epochs, device)
    export(model, arguments.output)
    print(f"exported {arguments.output} ({math.ceil(arguments.output.stat().st_size / 1e6)} MB)")


if __name__ == "__main__":
    main()

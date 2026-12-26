

import argparse
import copy
import math
import time
from dataclasses import dataclass
from pathlib import Path

# pbc comes first because it sets up the import path of the worker modules
from pbc import load_crops

import numpy as np
import torch
from torch.nn import functional as F

from preprocessing import CELL_INPUT_SIZE, REFERENCE_BACKGROUND
from bccd_types import load_typed_cells
from classifier_model import CellClassifier
from embedder import CLASSES

BATCH = 128
STAIN_VARIATION = 0.15
# bccd has under 200 training cells, so without a fixed share pbc would drown them
BCCD_SHARE = 0.2


@dataclass(frozen=True)
class Cells:
    crops: np.ndarray
    labels: np.ndarray


def augment(images: torch.Tensor) -> torch.Tensor:
    #vary what differs between microscopes: orientation, framing, stain, exposure and focus
    count, device = len(images), images.device
    angle = torch.rand(count, device=device) * 2 * math.pi
    zoom = torch.empty(count, device=device).uniform_(0.85, 1.2)
    flip = torch.randint(0, 2, (count,), device=device) * 2 - 1
    cos, sin = torch.cos(angle) * zoom, torch.sin(angle) * zoom
    shift = torch.empty(count, 2, device=device).uniform_(-0.1, 0.1)
    matrix = torch.stack([cos * flip, -sin, shift[:, 0], sin * flip, cos, shift[:, 1]], 1).view(-1, 2, 3)
    grid = F.affine_grid(matrix, images.shape, align_corners=False)
    images = F.grid_sample(images, grid, padding_mode="border", align_corners=False)

    def factor(low: float, high: float, channels: int = 1) -> torch.Tensor:
        return torch.empty(count, channels, 1, 1, device=device).uniform_(low, high)

    images = _restain(_blur(images, factor(0.1, 2.2)))
    return (images * factor(0.95, 1.05, 3) + torch.randn_like(images) * 0.015).clamp(0, 1)


def _restain(images: torch.Tensor) -> torch.Tensor:
    # work on absorbed light, where stain strength and color mix linearly and the background stays put
    count, device = len(images), images.device
    background = torch.tensor(REFERENCE_BACKGROUND[::-1], device=device).view(1, 3, 1, 1) / 255
    absorbed = -torch.log(images.clamp(min=0.02) / background)
    mixing = torch.eye(3, device=device) + torch.randn(count, 3, 3, device=device) * STAIN_VARIATION
    strength = torch.empty(count, 1, 1, 1, device=device).uniform_(0.35, 1.3)
    absorbed = torch.einsum("nij,njhw->nihw", mixing, absorbed) * strength
    return (background * torch.exp(-absorbed)).clamp(0, 1)


def _blur(images: torch.Tensor, sigma: torch.Tensor) -> torch.Tensor:
    count, channels, height, width = images.shape
    offsets = torch.arange(-5, 6, device=images.device).float()
    kernel = torch.exp(-(offsets**2) / (2 * sigma.view(-1, 1) ** 2))
    kernel = (kernel / kernel.sum(1, keepdim=True)).repeat_interleave(channels, 0)
    flat = F.pad(images.reshape(1, -1, height, width), (5, 5, 5, 5), mode="replicate")
    flat = F.conv2d(flat, kernel.view(-1, 1, 1, 11), groups=count * channels)
    flat = F.conv2d(flat, kernel.view(-1, 1, 11, 1), groups=count * channels)
    return flat.view(count, channels, height, width)


def to_input(crops: np.ndarray, device: torch.device) -> torch.Tensor:
    rgb = torch.from_numpy(crops[..., ::-1].copy()).to(device, non_blocking=True)
    return rgb.permute(0, 3, 1, 2).float() / 255


def sampling_weights(labels: np.ndarray) -> np.ndarray:
    # softened balancing: rare types matter, but should not be repeated to death
    weights = (1 / np.sqrt(np.bincount(labels)))[labels]
    return weights / weights.sum()


def train(pbc: Cells, bccd: Cells, pbc_val: Cells, bccd_val: Cells, epochs: int, device: torch.device):
    crops, labels = np.concatenate([pbc.crops, bccd.crops]), np.concatenate([pbc.labels, bccd.labels])
    weights = np.concatenate(
        [sampling_weights(pbc.labels) * (1 - BCCD_SHARE), sampling_weights(bccd.labels) * BCCD_SHARE]
    )
    steps = len(labels) // BATCH

    model = CellClassifier(len(CLASSES)).to(device)
    best, best_score = None, -1.0
    optimizer = torch.optim.AdamW(model.parameters(), weight_decay=0.02)
    schedule = torch.optim.lr_scheduler.OneCycleLR(optimizer, 6e-4, epochs * steps, pct_start=0.2)
    for epoch in range(epochs):
        started, total = time.time(), 0.0
        model.train()
        order = torch.multinomial(torch.from_numpy(weights), steps * BATCH, replacement=True).numpy()
        for step in range(steps):
            rows = order[step * BATCH : (step + 1) * BATCH]
            images = augment(to_input(crops[rows], device))
            target = torch.from_numpy(labels[rows]).to(device)
            with torch.autocast(device.type, dtype=torch.bfloat16):
                logits, _ = model(images)
            loss = F.cross_entropy(logits.float(), target, label_smoothing=0.05)
            optimizer.zero_grad()
            loss.backward()
            optimizer.step()
            schedule.step()
            total += loss.item()
        scores = [accuracy(confusion(model, cells, device)) for cells in (pbc_val, bccd_val)]
        print(
            f"epoch {epoch + 1}/{epochs} loss {total / steps:.3f} val pbc {scores[0]:.4f} "
            f"bccd {scores[1]:.3f} {time.time() - started:.0f}s",
            flush=True,
        )
        if sum(scores) > best_score:
            best, best_score = copy.deepcopy(model), sum(scores)
    return best


@torch.no_grad()
def confusion(model: CellClassifier, cells: Cells, device: torch.device) -> np.ndarray:
    model.eval()
    matrix = np.zeros((len(CLASSES), len(CLASSES)), int)
    for start in range(0, len(cells.labels), 256):
        batch = slice(start, start + 256)
        predicted = model(to_input(cells.crops[batch], device))[0].argmax(1).cpu().numpy()
        np.add.at(matrix, (cells.labels[batch], predicted), 1)
    return matrix


def accuracy(matrix: np.ndarray) -> float:
    return float(np.trace(matrix) / matrix.sum())


def report(matrix: np.ndarray) -> None:
    for index, name in enumerate(CLASSES):
        if not matrix[index].any():
            continue
        recall = matrix[index, index] / max(matrix[index].sum(), 1)
        precision = matrix[index, index] / max(matrix[:, index].sum(), 1)
        print(f"{name:21} recall {recall:.3f} precision {precision:.3f} count {matrix[index].sum()}")
    print(f"accuracy {accuracy(matrix):.4f}")
    print(matrix)


def export(model: CellClassifier, output: Path) -> None:
    output.parent.mkdir(parents=True, exist_ok=True)
    example = torch.zeros(1, 3, CELL_INPUT_SIZE, CELL_INPUT_SIZE)
    torch.onnx.export(
        model.cpu().eval(), (example,), str(output), input_names=["rgb"], output_names=["logits", "embedding"],
        dynamic_axes={name: {0: "cells"} for name in ("rgb", "logits", "embedding")}, opset_version=17, dynamo=False,
    )


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--pbc", type=Path, required=True)
    parser.add_argument("--bccd", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--epochs", type=int, default=15)
    arguments = parser.parse_args()

    torch.manual_seed(0)
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    crops, labels, splits = load_crops(arguments.pbc, arguments.pbc.parent / "crops.npz")
    pbc = [Cells(crops[splits == split], labels[splits == split]) for split in range(3)]
    bccd = [
        Cells(*load_typed_cells(arguments.bccd / "BCCD", arguments.bccd / "labels.csv", split))
        for split in ("train", "val", "test")
    ]
    model = train(pbc[0], bccd[0], pbc[1], bccd[1], arguments.epochs, device)
    for name, cells in (("pbc", pbc[2]), ("bccd", bccd[2])):
        print(f"--- {name} test")
        report(confusion(model, cells, device))
    export(model, arguments.output)
    print(f"exported {arguments.output} ({math.ceil(arguments.output.stat().st_size / 1e6)} MB)")


if __name__ == "__main__":
    main()

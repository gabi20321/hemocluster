import torch
from torch import nn
from torch.nn import functional as F
from torchvision.models import ResNet18_Weights, resnet18

from bccd import CLASSES

STRIDE = 4


class CellDetector(nn.Module):
    # centernet-style detector: each cell is a heatmap peak plus a box size and offset.
    # peaks suit crowded smears because overlapping cells keep separate centers, and unlike
    # anchor detectors the export needs no custom onnx operators.
    

    def __init__(self, pretrained: bool = True) -> None:
        super().__init__()
        net = resnet18(weights=ResNet18_Weights.DEFAULT if pretrained else None)
        self.stem = nn.Sequential(net.conv1, net.bn1, net.relu, net.maxpool)
        # without the last stage the model is four times smaller, and cells need no wider context
        self.stages = nn.ModuleList([net.layer1, net.layer2, net.layer3])
        self.laterals = nn.ModuleList([nn.Conv2d(channels, 96, 1) for channels in (64, 128, 256)])
        self.smooth = nn.Sequential(nn.Conv2d(96, 96, 3, padding=1, bias=False), nn.BatchNorm2d(96), nn.ReLU())
        self.heatmap = _head(len(CLASSES))
        self.box = _head(4)
        # start with rare peaks, otherwise the first steps drown in false positives
        nn.init.constant_(self.heatmap[-1].bias, -2.2)
        self.register_buffer("mean", torch.tensor([0.485, 0.456, 0.406]).view(1, 3, 1, 1))
        self.register_buffer("std", torch.tensor([0.229, 0.224, 0.225]).view(1, 3, 1, 1))

    def forward(self, rgb: torch.Tensor) -> tuple[torch.Tensor, torch.Tensor]:
        """rgb in 0..1; returns heatmap logits and (width, height, dx, dy) in stride units"""
        x = self.stem((rgb - self.mean) / self.std)
        features = []
        for stage, lateral in zip(self.stages, self.laterals):
            x = stage(x)
            features.append(lateral(x))
        merged = features.pop()
        while features:
            merged = features.pop() + F.interpolate(merged, scale_factor=2.0, mode="nearest")
        merged = self.smooth(merged)
        return self.heatmap(merged), self.box(merged)


class ExportWrapper(nn.Module):
    """adds peak picking, so the worker only has to threshold scores"""

    def __init__(self, detector: CellDetector) -> None:
        super().__init__()
        self.detector = detector

    def forward(self, rgb: torch.Tensor) -> tuple[torch.Tensor, torch.Tensor]:
        logits, box = self.detector(rgb)
        scores = logits.sigmoid()
        peaks = scores * (F.max_pool2d(scores, 3, stride=1, padding=1) == scores)
        return peaks, box


def _head(outputs: int) -> nn.Sequential:
    return nn.Sequential(nn.Conv2d(96, 96, 3, padding=1), nn.ReLU(), nn.Conv2d(96, outputs, 1))

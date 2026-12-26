import torch
from torch import nn
from torch.nn import functional as F
from torchvision.models import ResNet18_Weights, resnet18


class CellClassifier(nn.Module):
    """resnet18 whose class scores are cosine similarities to one direction per class.

    training therefore shapes the same normalized embedding that similarity search compares.
    """

    SCALE = 16.0

    def __init__(self, classes: int, pretrained: bool = True) -> None:
        super().__init__()
        self.backbone = resnet18(weights=ResNet18_Weights.DEFAULT if pretrained else None)
        self.backbone.fc = nn.Identity()
        self.directions = nn.Parameter(torch.randn(classes, 512))
        self.register_buffer("mean", torch.tensor([0.485, 0.456, 0.406]).view(1, 3, 1, 1))
        self.register_buffer("std", torch.tensor([0.229, 0.224, 0.225]).view(1, 3, 1, 1))

    def forward(self, rgb: torch.Tensor) -> tuple[torch.Tensor, torch.Tensor]:
        """rgb in 0..1; returns class logits and unit-length embeddings"""
        embedding = F.normalize(self.backbone((rgb - self.mean) / self.std), dim=1)
        return self.SCALE * embedding @ F.normalize(self.directions, dim=1).T, embedding

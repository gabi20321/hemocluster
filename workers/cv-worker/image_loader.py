from pathlib import Path

import cv2
import numpy as np

from errors import UnprocessableFieldError


def load_image(upload_root: Path, storage_key: str) -> np.ndarray:
    path = (upload_root / storage_key).resolve()
    if not path.is_relative_to(upload_root):
        raise UnprocessableFieldError("storage key escapes the upload root")

    try:
        data = path.read_bytes()
    except FileNotFoundError:
        raise UnprocessableFieldError("image file is missing") from None

    # imdecode avoids imread, which fails on non-ascii windows paths
    try:
        image = cv2.imdecode(np.frombuffer(data, np.uint8), cv2.IMREAD_COLOR)
    except cv2.error:
        image = None
    if image is None:
        raise UnprocessableFieldError("image could not be decoded")
    return image

import boto3
import cv2
import numpy as np
from botocore.config import Config

from config import Settings
from errors import UnprocessableFieldError


class ImageStore:
    """reads field images from any s3 compatible server, such as minio"""

    def __init__(self, settings: Settings) -> None:
        self.bucket = settings.s3_bucket
        self.client = boto3.client(
            "s3",
            endpoint_url=settings.s3_endpoint_url,
            aws_access_key_id=settings.s3_access_key,
            aws_secret_access_key=settings.s3_secret_key,
            # required for signing, but servers other than aws ignore it
            region_name="us-east-1",
            # keeps a slow download well inside the job lease; the job itself is retried later
            config=Config(
                connect_timeout=5,
                read_timeout=30,
                retries={"total_max_attempts": 2, "mode": "standard"},
                s3={"addressing_style": "path"},
            ),
        )

    def read(self, storage_key: str) -> bytes | None:
        """returns None when the image does not exist"""
        try:
            return self.client.get_object(Bucket=self.bucket, Key=storage_key)["Body"].read()
        except self.client.exceptions.NoSuchKey:
            return None


def load_image(images: ImageStore, storage_key: str) -> np.ndarray:
    data = images.read(storage_key)
    if data is None:
        raise UnprocessableFieldError("image file is missing")

    try:
        image = cv2.imdecode(np.frombuffer(data, np.uint8), cv2.IMREAD_COLOR)
    except cv2.error:
        image = None
    if image is None:
        raise UnprocessableFieldError("image could not be decoded")
    return image

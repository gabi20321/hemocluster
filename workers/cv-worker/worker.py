import logging
import signal
import threading

import numpy as np
import psycopg

import db
from config import Settings, load_settings
from detector import CellDetector
from embedder import CellCrop, CellEmbedder, OnnxCellEmbedder
from errors import UnprocessableFieldError
from image_loader import ImageStore, load_image
from morphometry import measure
from preprocessing import balance_background
from quality_gate import assess_quality
from segmentation import segment_cells

POLL_SECONDS = 2.0
RECONNECT_SECONDS = 5.0
# outside this range the scale is a typo, and resizing to the model scale would be meaningless
UM_PER_PIXEL_RANGE = (0.02, 1.0)

logger = logging.getLogger("cv-worker")


def analyze_cells(
    image: np.ndarray, um_per_pixel: float, detector: CellDetector, embedder: CellEmbedder
) -> list[db.CellRecord]:
    cells = segment_cells(image, detector.detect(image, um_per_pixel))
    # the classifier was trained on corrected colors, so other stains need the same correction
    balanced = balance_background(image)
    crops = [
        CellCrop(
            balanced[cell.detection.window],
            cell.mask,
            cell.detection.label,
            cell.detection.score,
            measure(cell, um_per_pixel),
        )
        for cell in cells
    ]
    return [
        db.CellRecord(
            bbox_x=cell.detection.x,
            bbox_y=cell.detection.y,
            bbox_w=cell.detection.width,
            bbox_h=cell.detection.height,
            area_um2=crop.morphometry.area_um2,
            circularity=crop.morphometry.circularity,
            nc_ratio=crop.morphometry.nc_ratio,
            predicted_class=prediction.predicted_class,
            confidence=prediction.confidence,
            model_version=embedder.model_version,
            embedding=prediction.embedding,
        )
        for cell, crop, prediction in zip(cells, crops, embedder.predict(crops), strict=True)
    ]


def process_job(
    connection: psycopg.Connection, images: ImageStore, detector: CellDetector, embedder: CellEmbedder, job: db.Job
) -> None:
    try:
        smallest, largest = UM_PER_PIXEL_RANGE
        if not smallest <= job.um_per_pixel <= largest:
            raise UnprocessableFieldError(f"um_per_pixel must be between {smallest} and {largest}")

        image = load_image(images, job.storage_key)
        quality = assess_quality(image)
        # reject blurry fields before running segmentation and inference
        if quality.rejection_reason:
            db.reject_job(connection, job, quality.sharpness, quality.rejection_reason)
            logger.info("job %s rejected: %s", job.id, quality.rejection_reason)
            return

        cells = analyze_cells(image, job.um_per_pixel, detector, embedder)
        db.complete_job(connection, job, quality.sharpness, cells)
        logger.info("job %s done: %d cells", job.id, len(cells))
    except UnprocessableFieldError as error:
        logger.warning("job %s failed: %s", job.id, error)
        db.fail_job(connection, job, str(error), retryable=False)
    except (db.LeaseLostError, psycopg.OperationalError):
        raise
    except Exception as error:
        logger.exception("job %s crashed on attempt %d", job.id, job.attempts)
        # the api exposes this message, so keep details such as paths in the log only
        db.fail_job(connection, job, f"unexpected worker error: {type(error).__name__}", retryable=True)


def run(settings: Settings, detector: CellDetector, embedder: CellEmbedder, stop: threading.Event) -> None:
    images = ImageStore(settings)
    while not stop.is_set():
        try:
            with db.connect(settings.database_url) as connection:
                logger.info("connected, polling for jobs with %s", embedder.model_version)
                _poll(connection, images, detector, embedder, stop)
        except psycopg.OperationalError as error:
            logger.error("database unavailable, retrying: %s", error)
            stop.wait(RECONNECT_SECONDS)


def _poll(
    connection: psycopg.Connection,
    images: ImageStore,
    detector: CellDetector,
    embedder: CellEmbedder,
    stop: threading.Event,
) -> None:
    # stop is only checked between jobs, so a claimed job always finishes first
    while not stop.is_set():
        job = db.claim_job(connection)
        if job is None:
            stop.wait(POLL_SECONDS)
            continue
        try:
            process_job(connection, images, detector, embedder, job)
        except db.LeaseLostError:
            logger.warning("job %s was taken over, result dropped", job.id)


def main() -> None:
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s %(message)s")
    stop = threading.Event()
    for signal_number in (signal.SIGINT, signal.SIGTERM):
        signal.signal(signal_number, lambda *_: stop.set())
    run(load_settings(), CellDetector(), OnnxCellEmbedder(), stop)
    logger.info("stopped")


if __name__ == "__main__":
    main()

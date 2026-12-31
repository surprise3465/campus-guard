from __future__ import annotations

from dataclasses import asdict, dataclass

import cv2
import numpy as np


@dataclass(frozen=True)
class LetterboxMeta:
    orig_h: int
    orig_w: int
    gain: float
    pad_x: float
    pad_y: float

    def to_dict(self) -> dict[str, int | float]:
        return asdict(self)


def letterbox(
    image: np.ndarray,
    size: int = 320,
    color: tuple[int, int, int] = (114, 114, 114),
) -> tuple[np.ndarray, LetterboxMeta]:
    if image.ndim != 3 or image.shape[2] != 3:
        raise ValueError("image must have shape HxWx3")

    orig_h, orig_w = image.shape[:2]
    gain = min(size / orig_h, size / orig_w)
    new_w = max(1, round(orig_w * gain))
    new_h = max(1, round(orig_h * gain))
    resized = cv2.resize(image, (new_w, new_h), interpolation=cv2.INTER_LINEAR)

    padded = np.full((size, size, 3), color, dtype=image.dtype)
    pad_x = (size - new_w) // 2
    pad_y = (size - new_h) // 2
    padded[pad_y:pad_y + new_h, pad_x:pad_x + new_w] = resized

    return padded, LetterboxMeta(orig_h, orig_w, gain, pad_x, pad_y)


def preprocess_image(
    image: np.ndarray,
    size: int = 320,
    data_format: str = "nchw",
) -> tuple[np.ndarray, LetterboxMeta]:
    padded, meta = letterbox(image, size=size)
    rgb = cv2.cvtColor(padded, cv2.COLOR_BGR2RGB)
    if data_format == "nchw":
        tensor = np.ascontiguousarray(rgb.transpose(2, 0, 1)[None, ...], dtype=np.uint8)
    elif data_format == "nhwc":
        tensor = np.ascontiguousarray(rgb[None, ...], dtype=np.uint8)
    else:
        raise ValueError(f"unsupported data format: {data_format}")
    return tensor, meta


def xywh2xyxy(boxes: np.ndarray) -> np.ndarray:
    converted = np.array(boxes, dtype=np.float32, copy=True)
    center_x = converted[:, 0].copy()
    center_y = converted[:, 1].copy()
    half_w = converted[:, 2] / 2.0
    half_h = converted[:, 3] / 2.0
    converted[:, 0] = center_x - half_w
    converted[:, 1] = center_y - half_h
    converted[:, 2] = center_x + half_w
    converted[:, 3] = center_y + half_h
    return converted


def box_iou_one_to_many(box: np.ndarray, boxes: np.ndarray) -> np.ndarray:
    x1 = np.maximum(box[0], boxes[:, 0])
    y1 = np.maximum(box[1], boxes[:, 1])
    x2 = np.minimum(box[2], boxes[:, 2])
    y2 = np.minimum(box[3], boxes[:, 3])
    intersection = np.maximum(0.0, x2 - x1) * np.maximum(0.0, y2 - y1)

    box_area = max(0.0, float(box[2] - box[0])) * max(0.0, float(box[3] - box[1]))
    boxes_area = np.maximum(0.0, boxes[:, 2] - boxes[:, 0]) * np.maximum(
        0.0, boxes[:, 3] - boxes[:, 1]
    )
    union = box_area + boxes_area - intersection
    return np.divide(intersection, union, out=np.zeros_like(intersection), where=union > 0)


def nms(boxes: np.ndarray, scores: np.ndarray, iou_threshold: float) -> list[int]:
    order = np.argsort(scores)[::-1]
    kept: list[int] = []

    while order.size:
        current = int(order[0])
        kept.append(current)
        if order.size == 1:
            break
        remaining = order[1:]
        overlaps = box_iou_one_to_many(boxes[current], boxes[remaining])
        order = remaining[overlaps <= iou_threshold]

    return kept


def scale_boxes(boxes: np.ndarray, meta: LetterboxMeta) -> np.ndarray:
    restored = np.array(boxes, dtype=np.float32, copy=True)
    restored[:, [0, 2]] -= meta.pad_x
    restored[:, [1, 3]] -= meta.pad_y
    restored /= meta.gain
    restored[:, [0, 2]] = np.clip(restored[:, [0, 2]], 0.0, meta.orig_w)
    restored[:, [1, 3]] = np.clip(restored[:, [1, 3]], 0.0, meta.orig_h)
    return restored


def postprocess_yolo26(
    output: np.ndarray,
    meta: LetterboxMeta,
    *,
    conf_threshold: float = 0.25,
    iou_threshold: float = 0.7,
    max_detections: int = 300,
    class_names: tuple[str, ...] = ("knife", "pistol"),
) -> list[dict[str, int | float | str | list[float]]]:
    prediction = np.asarray(output, dtype=np.float32)
    if prediction.ndim == 3:
        prediction = prediction[0]
    prediction = prediction.T

    if prediction.shape[1] != 4 + len(class_names):
        raise ValueError(
            f"expected {4 + len(class_names)} output channels, got {prediction.shape[1]}"
        )

    boxes = xywh2xyxy(prediction[:, :4])
    class_scores = prediction[:, 4:]
    class_ids = np.argmax(class_scores, axis=1)
    confidences = class_scores[np.arange(class_scores.shape[0]), class_ids]

    valid = confidences >= conf_threshold
    boxes = boxes[valid]
    class_ids = class_ids[valid]
    confidences = confidences[valid]
    if boxes.size == 0:
        return []

    boxes = scale_boxes(boxes, meta)
    kept: list[int] = []
    for class_id in np.unique(class_ids):
        class_indices = np.flatnonzero(class_ids == class_id)
        local_kept = nms(
            boxes[class_indices],
            confidences[class_indices],
            iou_threshold=iou_threshold,
        )
        kept.extend(int(class_indices[index]) for index in local_kept)

    kept.sort(key=lambda index: float(confidences[index]), reverse=True)
    detections: list[dict[str, int | float | str | list[float]]] = []
    for index in kept[:max_detections]:
        class_id = int(class_ids[index])
        detections.append(
            {
                "class_id": class_id,
                "class_name": class_names[class_id],
                "confidence": float(confidences[index]),
                "xyxy": [float(value) for value in boxes[index]],
            }
        )
    return detections

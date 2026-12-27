import type { Box } from './api.ts';

export interface Size {
  width: number;
  height: number;
}

/** Screen position = image position * scale + offset. */
export interface View {
  scale: number;
  x: number;
  y: number;
}

const MAX_SCALE = 12;

export function fitView(image: Size, area: Size, padding = 16): View {
  const scale = Math.max(
    0.05,
    Math.min((area.width - 2 * padding) / image.width, (area.height - 2 * padding) / image.height),
  );
  return {
    scale,
    x: (area.width - image.width * scale) / 2,
    y: (area.height - image.height * scale) / 2,
  };
}

/** Zooms while the image point under (x, y) stays in place. */
export function zoomAt(view: View, factor: number, x: number, y: number, minScale: number): View {
  const scale = Math.min(MAX_SCALE, Math.max(minScale, view.scale * factor));
  const ratio = scale / view.scale;
  return { scale, x: x - (x - view.x) * ratio, y: y - (y - view.y) * ratio };
}

/** Boxes overlap often, so the smallest one under the pointer wins. */
export function cellAt<T extends Box>(cells: T[], view: View, x: number, y: number): T | undefined {
  const imageX = (x - view.x) / view.scale;
  const imageY = (y - view.y) / view.scale;
  const area = (box: Box) => (box.x2 - box.x1) * (box.y2 - box.y1);
  return cells
    .filter((box) => imageX >= box.x1 && imageX < box.x2 && imageY >= box.y1 && imageY < box.y2)
    .sort((a, b) => area(a) - area(b))[0];
}

/** A square crop with some context around the cell, moved inward at the image edge so it is never partly blank. */
export function cropAround(cell: { x1: number; y1: number; x2: number; y2: number }, image: Size) {
  const side = Math.min(Math.max(cell.x2 - cell.x1, cell.y2 - cell.y1) * 1.3, image.width, image.height);
  const inside = (center: number, length: number) => Math.min(Math.max(center - side / 2, 0), length - side);
  return {
    x: inside((cell.x1 + cell.x2) / 2, image.width),
    y: inside((cell.y1 + cell.y2) / 2, image.height),
    side,
  };
}

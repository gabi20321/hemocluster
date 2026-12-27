import assert from 'node:assert/strict';
import { test } from 'node:test';
import { cellAt, fitView, zoomAt, cropAround } from './geometry.ts';

test('fit centers the image inside the area', () => {
  assert.deepEqual(fitView({ width: 100, height: 50 }, { width: 220, height: 400 }, 10), { scale: 2, x: 10, y: 150 });
});

test('zoom keeps the point under the pointer fixed', () => {
  const before = { scale: 2, x: 10, y: 20 };
  const after = zoomAt(before, 1.5, 110, 80, 0.1);
  assert.equal(after.scale, 3);
  assert.equal((110 - after.x) / after.scale, (110 - before.x) / before.scale);
  assert.equal((80 - after.y) / after.scale, (80 - before.y) / before.scale);
  assert.equal(zoomAt(before, 0.001, 0, 0, 1).scale, 1);
});

test('the smallest overlapping box is picked and x2 is exclusive', () => {
  const large = { x1: 0, y1: 0, x2: 100, y2: 100 };
  const small = { x1: 10, y1: 10, x2: 20, y2: 20 };
  const view = { scale: 2, x: 5, y: 5 };
  assert.equal(cellAt([large, small], view, 35, 35), small);
  assert.equal(cellAt([large, small], view, 45, 45), large);
  assert.equal(cellAt([large, small], view, 205, 50), undefined);
});

test('a crop stays inside the image', () => {
  const image = { width: 200, height: 100 };
  assert.deepEqual(cropAround({ x1: 90, y1: 40, x2: 110, y2: 60 }, image), { x: 87, y: 37, side: 26 });
  assert.deepEqual(cropAround({ x1: 180, y1: 80, x2: 200, y2: 100 }, image), { x: 174, y: 74, side: 26 });
  assert.deepEqual(cropAround({ x1: 0, y1: 0, x2: 190, y2: 100 }, image), { x: 45, y: 0, side: 100 });
});

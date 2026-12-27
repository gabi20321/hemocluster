import assert from 'node:assert/strict';
import { test } from 'node:test';
import type { SlideListItem } from './api.ts';
import { findStartSlide } from './start.ts';

const slide = (slideId: string, status = 'REVIEW_REQUIRED') => ({ slideId, status, fieldCount: 1 }) as SlideListItem;

// every slide has one field and one lymphocyte, both named after the slide
function serve(similar: Record<string, object[]>) {
  globalThis.fetch = (async (url: string) => {
    const [, kind, id] = url.match(/\/api\/v1\/(\w+)\/(\w+)/)!;
    if (kind === 'slides') return Response.json({ fields: [{ fieldId: id, jobStatus: 'DONE' }] });
    if (kind === 'fields') return Response.json({ cells: [{ id, cellClass: 'LYMPHOCYTE' }] });
    return similar[id!] ? Response.json(similar[id!]) : new Response(null, { status: 500 });
  }) as typeof fetch;
}

test('starts on the newest slide with open matches of the same class', async () => {
  serve({
    other: [{ cellClass: 'RBC' }],
    locked: [{ cellClass: 'LYMPHOCYTE', slideSignedOff: true }],
    good: [{ cellClass: 'RBC' }, { cellClass: 'LYMPHOCYTE', slideSignedOff: false }],
  });
  const slides = [slide('signed', 'SIGNED_OFF'), slide('broken'), slide('other'), slide('locked'), slide('good')];
  assert.equal(await findStartSlide(slides), 'good');
  assert.equal(await findStartSlide(slides.slice(0, 4)), 'signed', 'falls back to the newest slide');
  assert.equal(await findStartSlide([]), undefined);
});

test('stops asking as soon as the login has ended', async () => {
  let requests = 0;
  globalThis.fetch = (async () => {
    requests++;
    return Response.json({ status: 401 }, { status: 401 });
  }) as typeof fetch;
  await assert.rejects(findStartSlide([slide('a'), slide('b'), slide('c')]));
  assert.equal(requests, 1);
});

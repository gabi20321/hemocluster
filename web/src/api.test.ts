import assert from 'node:assert/strict';
import { test } from 'node:test';
import { ApiError, download } from './api.ts';

const answer = (response: Response) => {
  globalThis.fetch = (async () => response) as typeof fetch;
};
const { signal } = new AbortController();

// both would fail on a missing document if they tried to save a file
test('an empty export is reported instead of saved', async () => {
  answer(new Response(''));
  assert.equal(await download('/exports/active-learning', 'cells.jsonl', signal), false);
});

test('a refused download fails with the reason and the wait', async () => {
  answer(Response.json({ status: 429, detail: 'Too many requests.' }, { status: 429, headers: { 'Retry-After': '12' } }));
  await assert.rejects(download('/exports/active-learning', 'cells.jsonl', signal), (error: ApiError) => {
    assert.equal(error.message, 'Too many requests.');
    assert.equal(error.problem.retryAfter, 12);
    return true;
  });
});

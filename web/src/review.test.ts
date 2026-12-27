import assert from 'node:assert/strict';
import { test } from 'node:test';
import { jobLabel, jobMessage } from './review.ts';

test('a requeued job reads as a retry, not as a new job', () => {
  const job = { jobStatus: 'QUEUED', attempts: 0, errorMessage: null } as const;
  assert.equal(jobLabel(job), 'Queued');
  const retry = { ...job, attempts: 2, errorMessage: 'worker stopped.' };
  assert.equal(jobLabel(retry), 'Waiting to retry');
  assert.equal(jobMessage(retry), 'Attempt 2 did not finish. Waiting to try again. Reason: worker stopped.');
  assert.equal(jobMessage({ ...job, jobStatus: 'DONE' }), undefined);
});

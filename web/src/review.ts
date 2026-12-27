import type { FieldJobStatus } from './api.ts';

/** Same rule as BatchReclassifyValidator in the api. */
export const isReviewerValid = (name: string) => {
  const trimmed = name.trim();
  return trimmed.length >= 2 && trimmed.length <= 128 && !/\p{Cc}/u.test(trimmed);
};

/** "3 cells on 2 slides"; a single cell needs no slide count. */
export const scopeText = (cells: number, slides: number) =>
  cells === 1 ? '1 cell' : `${cells} cells on ${slides} ${slides === 1 ? 'slide' : 'slides'}`;

type Job = Pick<FieldJobStatus, 'jobStatus' | 'attempts' | 'errorMessage'>;

// a failed attempt goes back to QUEUED, so only the attempt count tells a retry from a new job
const isRetry = (job: Job) => job.jobStatus === 'QUEUED' && job.attempts > 0;

const LABELS: Record<FieldJobStatus['jobStatus'], string> = {
  QUEUED: 'Queued',
  PROCESSING: 'Processing',
  DONE: 'Analysed',
  REJECTED_LOW_QUALITY: 'Rejected, low quality',
  FAILED: 'Failed',
  DEAD_LETTER: 'Failed after retries',
};

export const jobLabel = (job: Job) => (isRetry(job) ? 'Waiting to retry' : LABELS[job.jobStatus]);

/** Explains why a field has no cells to review yet; undefined once it is analysed. */
export function jobMessage(job: Job): string | undefined {
  const reason = job.errorMessage ? ` Reason: ${job.errorMessage.replace(/\.$/, '')}.` : '';
  if (isRetry(job)) return `Attempt ${job.attempts} did not finish. Waiting to try again.${reason}`;
  switch (job.jobStatus) {
    case 'QUEUED':
      return 'Waiting for analysis. If this does not change within a minute, check that the worker is running.';
    case 'PROCESSING':
      return job.attempts > 1 ? `Analysing cells, attempt ${job.attempts}.` : 'Analysing cells.';
    case 'REJECTED_LOW_QUALITY':
      return `Image quality is too low to analyse.${reason} Upload a clearer image.`;
    case 'FAILED':
      return `Analysis failed.${reason} Upload a different image.`;
    case 'DEAD_LETTER':
      return `Analysis failed after ${job.attempts} attempts.${reason} Upload the image again to retry.`;
    case 'DONE':
      return undefined;
  }
}

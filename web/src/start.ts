import {
  ApiError,
  request,
  type FieldCell,
  type FieldCells,
  type FieldJobStatus,
  type SimilarCell,
  type SlideListItem,
  type SlideStatusResponse,
} from './api.ts';

export const SIMILAR_LIMIT = 24;
// each candidate costs up to three requests
const MAX_CANDIDATES = 10;

/** A field can have several jobs; the api returns them oldest first, so the last one is current. */
export const latestJobs = (jobs: FieldJobStatus[]) => [...new Map(jobs.map((job) => [job.fieldId, job])).values()];

/** Opens on a white cell when there is one, since those need the most review. */
export const defaultCell = (cells: FieldCell[]) =>
  cells.find((cell) => cell.cellClass !== 'RBC' && cell.cellClass !== 'PLATELET') ?? cells[0];

export const similarPath = (cellId: string) => `/cells/${cellId}/similar?limit=${SIMILAR_LIMIT}`;

/** True when the cell the slide opens on has similar cells of its own class that can still be changed. */
async function opensWithMatches(slideId: string, signal?: AbortSignal): Promise<boolean> {
  const { fields } = await request<SlideStatusResponse>(`/slides/${slideId}/status`, { signal });
  const field = latestJobs(fields).find((item) => item.jobStatus === 'DONE');
  if (!field) return false;
  const cell = defaultCell((await request<FieldCells>(`/fields/${field.fieldId}/cells`, { signal })).cells);
  if (!cell) return false;
  const similar = await request<SimilarCell[]>(similarPath(cell.id), { signal });
  return similar.some((item) => item.cellClass === cell.cellClass && !item.slideSignedOff);
}

/** Picks the newest slide that opens with similar cells to correct, or else the newest slide. Fails when the login or the page ended. */
export async function findStartSlide(slides: SlideListItem[], signal?: AbortSignal): Promise<string | undefined> {
  const candidates = slides.filter((slide) => slide.status === 'REVIEW_REQUIRED' && slide.fieldCount > 0);
  for (const { slideId } of candidates.slice(0, MAX_CANDIDATES)) {
    const matches = await opensWithMatches(slideId, signal).catch((error: unknown) => {
      if (signal?.aborted || (error instanceof ApiError && error.problem.status === 401)) throw error;
      // a slide that fails to load is just not a good place to start
      return false;
    });
    if (matches) return slideId;
  }
  return slides[0]?.slideId;
}

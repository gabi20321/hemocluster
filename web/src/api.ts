import { useCallback, useEffect, useState } from 'react';

export type SlideStatus = 'QUEUED' | 'PROCESSING' | 'REVIEW_REQUIRED' | 'SIGNED_OFF';
export type JobStatus = 'QUEUED' | 'PROCESSING' | 'DONE' | 'REJECTED_LOW_QUALITY' | 'FAILED' | 'DEAD_LETTER';

export interface SlideListItem {
  slideId: string;
  externalSampleId: string;
  status: SlideStatus;
  createdAt: string;
  fieldCount: number;
}

export interface FieldJobStatus {
  fieldId: string;
  jobId: string;
  jobStatus: JobStatus;
  attempts: number;
  qualityScore: number | null;
  errorMessage: string | null;
}

export interface SlideStatusResponse {
  slideId: string;
  externalSampleId: string;
  status: SlideStatus;
  createdAt: string;
  updatedAt: string;
  fields: FieldJobStatus[];
}

export interface SlideSummary {
  slideId: string;
  externalSampleId: string;
  status: SlideStatus;
  totalCells: number;
  differential: {
    cellClass: string;
    count: number;
    percentOfCells: number;
    percentOfWhiteCells: number | null;
  }[];
  rbcSize: {
    count: number;
    meanAreaUm2: number | null;
    stdDevAreaUm2: number | null;
    coefficientOfVariationPercent: number | null;
    p25AreaUm2: number | null;
    medianAreaUm2: number | null;
    p75AreaUm2: number | null;
  };
}

// native image pixels; x2 and y2 are exclusive
export interface Box {
  x1: number;
  y1: number;
  x2: number;
  y2: number;
}

export interface CellVersion {
  id: string;
  version: number;
}

export interface FieldCell extends Box, CellVersion {
  cellClass: string;
  predictedClass: string;
  confidence: number;
  areaUm2: number;
  circularity: number;
  ncRatio: number;
  modelVersion: string;
}

export interface FieldCells {
  fieldId: string;
  imageWidth: number | null;
  imageHeight: number | null;
  cells: FieldCell[];
}

export interface SimilarCell extends Box, CellVersion {
  fieldId: string;
  slideId: string;
  externalSampleId: string;
  slideSignedOff: boolean;
  cellClass: string;
  confidence: number;
  similarity: number;
}

export interface UploadResult {
  slideId: string;
  fieldId: string;
  jobId: string;
  alreadyUploaded: boolean;
}

export interface ReclassifyResult {
  batchId: string;
  newClass: string;
  cells: CellVersion[];
}

export interface UndoResult {
  batchId: string;
  undoneBatchId: string;
  cells: CellVersion[];
}

interface Problem {
  status?: number;
  detail?: string;
  title?: string;
  errors?: Record<string, string[]>;
  code?: 'STALE_CELLS' | 'SLIDE_SIGNED_OFF';
  cellIds?: string[];
}

export class ApiError extends Error {
  readonly problem: Problem;

  constructor(problem: Problem) {
    super(
      problem.detail ??
        (problem.errors && Object.values(problem.errors).flat().join(' ')) ??
        problem.title ??
        'The API did not answer. Check that it is running, then try again.',
    );
    this.problem = problem;
  }
}

export async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(`/api/v1${path}`, init).catch((error: unknown) => {
    if (init?.signal?.aborted) throw error;
    throw new ApiError({});
  });
  if (!response.ok) {
    // a proxy or size limit can answer without a json body
    throw new ApiError(await response.json().catch(() => ({})));
  }
  return response.json();
}

export const imageUrl = (fieldId: string) => `/api/v1/fields/${fieldId}/image`;

export const uploadField = (form: FormData) => request<UploadResult>('/fields', { method: 'POST', body: form });

const post = <T>(path: string, body: object) =>
  request<T>(path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });

export const reclassify = (cells: CellVersion[], newClass: string, reviewedBy: string) =>
  post<ReclassifyResult>('/cells/batch-reclassify', {
    cells: cells.map(({ id, version }) => ({ id, version })),
    newClass,
    reviewedBy,
  });

export const undoBatch = (batchId: string, cells: CellVersion[], reviewedBy: string) =>
  post<UndoResult>(`/cells/batch-reclassify/${batchId}/undo`, { cells, reviewedBy });

/** Loads a path; reloading keeps the previous data visible until the new data arrives. */
export function useGet<T>(path: string | null, key: number | string = '') {
  const [tick, setTick] = useState(0);
  const [state, setState] = useState<{ path: string | null; id: string; data?: T; error?: string }>({
    path: null,
    id: '',
  });
  const id = `${path}#${key}#${tick}`;

  useEffect(() => {
    if (!path) return;
    const controller = new AbortController();
    request<T>(path, { signal: controller.signal }).then(
      (data) => {
        if (!controller.signal.aborted) setState({ path, id, data });
      },
      (error: Error) => {
        if (controller.signal.aborted) return;
        setState((old) => ({ path, id, data: old.path === path ? old.data : undefined, error: error.message }));
      },
    );
    return () => controller.abort();
  }, [path, id]);

  const current = state.path === path ? state : undefined;
  return {
    data: current?.data,
    error: current?.error,
    pending: path !== null && state.id !== id,
    loadedId: state.id,
    reload: useCallback(() => setTick((value) => value + 1), []),
  };
}

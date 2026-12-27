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
  signedBy: string | null;
  signedAt: string | null;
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

export interface User {
  username: string;
  role: 'VIEWER' | 'REVIEWER' | 'ADMIN';
}

export interface ManagedUser extends User {
  id: string;
  disabled: boolean;
}

export interface SlideIntegrity {
  status: 'NOT_SIGNED' | 'VALID' | 'MISMATCH';
  stateHash: string;
  signedHash: string | null;
  signedBy: string | null;
  signedAt: string | null;
  cellCount: number;
  reviewedCellCount: number;
}

interface Problem {
  status?: number;
  detail?: string;
  title?: string;
  errors?: Record<string, string[]>;
  code?:
    | 'STALE_CELLS'
    | 'SLIDE_SIGNED_OFF'
    | 'SLIDE_NOT_READY'
    | 'SLIDE_CHANGED'
    | 'USERNAME_TAKEN'
    | 'OWN_ROLE'
    | 'RATE_LIMITED'
    | 'STORAGE_UNAVAILABLE';
  cellIds?: string[];
  /** Seconds to wait, only set when there were too many requests. */
  retryAfter?: number;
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

let sessionExpired = () => {};

/** Calls the listener when the api no longer accepts the login. Returns a function that stops listening. */
export function onSessionExpired(listener: () => void) {
  sessionExpired = listener;
  return () => {
    sessionExpired = () => {};
  };
}

/** Fails with an ApiError for every answer that is not a success. */
async function send(path: string, init?: RequestInit): Promise<Response> {
  const response = await fetch(`/api/v1${path}`, init).catch((error: unknown) => {
    if (init?.signal?.aborted) throw error;
    throw new ApiError({});
  });
  if (!response.ok) {
    // the login requests handle this themselves
    if (response.status === 401 && !path.startsWith('/auth/')) sessionExpired();
    // a proxy or size limit can answer without a json body
    const problem = await response.json().catch(() => ({}));
    const retryAfter = Number(response.headers.get('Retry-After')) || undefined;
    throw new ApiError({ ...problem, retryAfter });
  }
  return response;
}

export async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await send(path, init);
  const empty = response.status === 204 || response.headers.get('Content-Length') === '0';
  return empty ? (undefined as T) : response.json();
}

/** Saves the answer as a file. Returns false, and saves nothing, when it is empty. */
export async function download(path: string, fileName: string, signal: AbortSignal): Promise<boolean> {
  const response = await send(path, { signal });
  const file = await response.blob().catch((error: unknown) => {
    if (signal.aborted) throw error;
    throw new ApiError({ detail: 'The download was interrupted. Try again.' });
  });
  if (file.size === 0) return false;
  const link = document.createElement('a');
  link.href = URL.createObjectURL(file);
  link.download = fileName;
  link.click();
  // some browsers still read the file after the click
  setTimeout(() => URL.revokeObjectURL(link.href), 60_000);
  return true;
}

export const imageUrl = (fieldId: string) => `/api/v1/fields/${fieldId}/image`;

export const uploadField = (form: FormData) => request<UploadResult>('/fields', { method: 'POST', body: form });

const sendJson = <T>(method: string, path: string, body: object) =>
  request<T>(path, { method, headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });

const post = <T>(path: string, body: object) => sendJson<T>('POST', path, body);

export const reclassify = (cells: CellVersion[], newClass: string) =>
  post<ReclassifyResult>('/cells/batch-reclassify', {
    cells: cells.map(({ id, version }) => ({ id, version })),
    newClass,
  });

export const undoBatch = (batchId: string, cells: CellVersion[]) =>
  post<UndoResult>(`/cells/batch-reclassify/${batchId}/undo`, { cells });

export const getSession = () => request<User>('/auth/me');

export const login = (username: string, password: string) => post<User>('/auth/login', { username, password });

export const register = (username: string, password: string) => post<User>('/auth/register', { username, password });

export const setUserRole = (id: string, role: User['role']) => sendJson<void>('PUT', `/users/${id}/role`, { role });

export const logout = () => request<void>('/auth/logout', { method: 'POST' });

export const getIntegrity = (slideId: string) => request<SlideIntegrity>(`/slides/${slideId}/integrity`);

export const signOffSlide = (slideId: string, stateHash: string) =>
  post<SlideIntegrity>(`/slides/${slideId}/sign-off`, { stateHash });

/** Loads a path; reloading keeps the previous data visible until the new data arrives. Waits and retries when there were too many requests. */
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
    let retry: number | undefined;
    request<T>(path, { signal: controller.signal }).then(
      (data) => {
        if (!controller.signal.aborted) setState({ path, id, data });
      },
      (failure: ApiError) => {
        if (controller.signal.aborted) return;
        const limited = failure.problem?.code === 'RATE_LIMITED';
        if (limited) retry = window.setTimeout(() => setTick((value) => value + 1), (failure.problem.retryAfter ?? 1) * 1000);
        const error = limited ? 'Too many requests at once. This loads again by itself in a moment.' : failure.message;
        setState((old) => ({ path, id, data: old.path === path ? old.data : undefined, error }));
      },
    );
    return () => {
      clearTimeout(retry);
      controller.abort();
    };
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

import { useEffect, useRef, useState } from 'react';
import {
  ApiError,
  reclassify,
  undoBatch,
  useGet,
  type CellVersion,
  type FieldCells,
  type SimilarCell,
  type SlideListItem,
  type SlideStatusResponse,
  type SlideSummary,
  type UploadResult,
} from './api.ts';
import { classSign } from './classes.ts';
import { Hemogram, ReclassifyForm, SelectedCell, SimilarStrip } from './Inspector.tsx';
import { isReviewerValid, jobMessage, scopeText } from './review.ts';
import { Sidebar } from './Sidebar.tsx';
import { defaultCell, findStartSlide, latestJobs, similarPath } from './start.ts';
import { Viewer } from './Viewer.tsx';

const POLL_MS = 3000;
const REVIEWER_KEY = 'hemocluster.reviewer';
const NONE: ReadonlySet<string> = new Set();
const NO_CELLS: FieldCells['cells'] = [];

interface Notice {
  kind: 'success' | 'error';
  text: string;
  /** Set while the last batch can still be undone. */
  undo?: { batchId: string; cells: CellVersion[]; scope: string; reviewedBy: string };
}

export function App() {
  const [pickedSlide, setPickedSlide] = useState<string>();
  const [pickedField, setPickedField] = useState<string>();
  const [pickedCell, setPickedCell] = useState<string>();
  const [checked, setChecked] = useState<ReadonlySet<string>>(NONE);
  const [stale, setStale] = useState<ReadonlySet<string>>(NONE);
  const [newClass, setNewClass] = useState('');
  const [reviewer, setReviewer] = useState(() => localStorage.getItem(REVIEWER_KEY) ?? '');
  const [saving, setSaving] = useState(false);
  const [notice, setNotice] = useState<Notice | null>(null);

  const slides = useGet<SlideListItem[]>('/slides');
  const slideId = pickedSlide;
  const slideList = slides.data;
  useEffect(() => {
    if (pickedSlide || !slideList?.length) return;
    let active = true;
    findStartSlide(slideList).then((id) => active && setPickedSlide(id));
    return () => {
      active = false;
    };
  }, [pickedSlide, slideList]);

  const status = useGet<SlideStatusResponse>(slideId ? `/slides/${slideId}/status` : null);
  const fields = latestJobs(status.data?.fields ?? []);
  const finished = fields.filter((field) => field.jobStatus === 'DONE').length;
  const summary = useGet<SlideSummary>(slideId ? `/slides/${slideId}/summary` : null, finished);

  const field =
    fields.find((item) => item.fieldId === pickedField) ??
    fields.find((item) => item.jobStatus === 'DONE') ??
    fields[0];

  // pin the default, so a poll that finishes another field never swaps the view during a review
  const defaultField = pickedField || field?.jobStatus !== 'DONE' ? undefined : field.fieldId;
  useEffect(() => {
    if (defaultField) setPickedField(defaultField);
  }, [defaultField]);

  const fieldCells = useGet<FieldCells>(field ? `/fields/${field.fieldId}/cells` : null, field?.jobStatus);
  const cells = fieldCells.data?.cells ?? NO_CELLS;

  const cell = cells.find((item) => item.id === pickedCell) ?? defaultCell(cells);
  const similar = useGet<SimilarCell[]>(cell ? similarPath(cell.id) : null);

  // the two reload separately, and a new class next to old matches would sort them into the wrong group
  const strip = useRef({ cellId: cell?.id, cellClass: cell?.cellClass, cells: similar.data });
  if (strip.current.cellId !== cell?.id || !(fieldCells.pending || similar.pending)) {
    strip.current = { cellId: cell?.id, cellClass: cell?.cellClass, cells: similar.data };
  }

  const active = status.data?.status === 'QUEUED' || status.data?.status === 'PROCESSING';
  const { reload: reloadStatus, loadedId } = status;
  const { reload: reloadSlides } = slides;
  useEffect(() => {
    if (!active) return;
    // scheduled after each answer, so a slow api is never asked twice at once
    const timer = setTimeout(() => {
      reloadStatus();
      reloadSlides();
    }, POLL_MS);
    return () => clearTimeout(timer);
  }, [active, loadedId, reloadStatus, reloadSlides]);

  const locked = status.data?.status === 'SIGNED_OFF';
  // a slide can be signed off after its cells were checked
  const extra = locked ? [] : (similar.data ?? []).filter((item) => checked.has(item.id) && !item.slideSignedOff);
  const picked = new Set(extra.map((item) => item.id));
  const batch: CellVersion[] = cell ? [cell, ...extra] : [];
  const scope = scopeText(batch.length, new Set([slideId, ...extra.map((item) => item.slideId)]).size);
  const previewClass = locked ? '' : newClass;

  function resetReview() {
    setChecked(NONE);
    setStale(NONE);
    setNewClass('');
    // the last batch can still be undone after moving on
    setNotice((old) => (old?.undo ? old : null));
  }

  // while saving, the result belongs to the cell on screen, so the view must not change under it
  function openSlide(id: string) {
    if (saving) return;
    setPickedSlide(id);
    setPickedField(undefined);
    setPickedCell(undefined);
    resetReview();
  }

  function openField(id: string) {
    if (saving) return;
    setPickedField(id);
    setPickedCell(undefined);
    resetReview();
  }

  function openCell(id: string) {
    if (saving || id === cell?.id) return;
    setPickedCell(id);
    resetReview();
  }

  function onUploaded(result: UploadResult) {
    if (!saving) {
      openSlide(result.slideId);
      setPickedField(result.fieldId);
    }
    slides.reload();
    status.reload();
  }

  function reloadCells() {
    // new classes and versions, also after a conflict
    fieldCells.reload();
    similar.reload();
    summary.reload();
  }

  function showFailure(error: ApiError, refusedText: string, unknownText: string, undo?: Notice['undo']) {
    // without a clear refusal from the api, the change may have gone through
    const refused = (error.problem?.status ?? 500) < 500;
    setNotice({
      kind: 'error',
      text: `${refused ? refusedText : unknownText} ${error.message}`,
      undo: refused ? undefined : undo,
    });
    slides.reload();
    status.reload();
  }

  async function undo(last: NonNullable<Notice['undo']>) {
    if (saving) return;
    setSaving(true);
    setStale(NONE);
    try {
      await undoBatch(last.batchId, last.cells, isReviewerValid(reviewer) ? reviewer.trim() : last.reviewedBy);
      setNotice({ kind: 'success', text: `Undone: ${last.scope} back to the previous class.` });
    } catch (failure) {
      const error = failure as ApiError;
      const changed = error.problem?.cellIds;
      if (error.problem?.code === 'STALE_CELLS' && changed) {
        setNotice({
          kind: 'error',
          text: `Nothing was undone. ${changed.length} of the ${last.cells.length} cells changed after this batch, so it can no longer be undone.`,
        });
      } else {
        showFailure(error, 'Nothing was undone.', 'The batch may not have been undone.', last);
      }
    } finally {
      setSaving(false);
      reloadCells();
    }
  }

  async function apply() {
    if (saving || !cell || !newClass || !isReviewerValid(reviewer)) return;
    setSaving(true);
    setNotice(null);
    setStale(NONE);
    // the default cell depends on its class, so pin it before the class changes
    setPickedCell(cell.id);
    const name = reviewer.trim();
    try {
      const result = await reclassify(batch, newClass, name);
      localStorage.setItem(REVIEWER_KEY, name);
      setNotice({
        kind: 'success',
        text: `Last batch: ${scope} set to ${classSign(result.newClass).name}.`,
        undo: { batchId: result.batchId, cells: result.cells, scope, reviewedBy: name },
      });
      setChecked(NONE);
      setNewClass('');
    } catch (failure) {
      const error = failure as ApiError;
      const changed = error.problem?.cellIds;
      if (error.problem?.code === 'STALE_CELLS' && changed) {
        setStale(new Set(changed));
        // choosing the class again is the check that someone looked at the new state
        setNewClass('');
        setNotice({
          kind: 'error',
          text: `Nothing was saved. ${changed.length === 1 ? '1 cell' : `${changed.length} cells`} changed after you loaded this page${
            changed.includes(cell.id) ? ', including the selected cell' : ''
          }. The latest classes are now shown. Check them, then choose the class again.`,
        });
      } else {
        showFailure(error, 'Nothing was saved.', 'This change may not have been saved.');
      }
    } finally {
      setSaving(false);
      reloadCells();
    }
  }

  const fieldNumber = field ? fields.indexOf(field) + 1 : 0;
  const message = !field
    ? undefined
    : (jobMessage(field) ??
      fieldCells.error ?? (fieldCells.data && cells.length === 0 ? 'No cells were detected in this field.' : undefined));

  return (
    <div className="workstation">
      <Sidebar
        slides={slides.data}
        error={slides.error ?? status.error}
        slideId={slideId}
        slideStatus={status.data?.status}
        fields={fields}
        fieldId={field?.fieldId}
        busy={saving}
        onSlide={openSlide}
        onField={openField}
        onUploaded={onUploaded}
        onRetry={() => {
          slides.reload();
          status.reload();
        }}
      />
      {field ? (
        <Viewer
          key={field.fieldId}
          fieldId={field.fieldId}
          title={`${status.data!.externalSampleId}, field ${fieldNumber}`}
          cells={cells}
          selectedId={cell?.id}
          marked={picked}
          previewClass={previewClass}
          message={message}
          busy={saving}
          onSelect={openCell}
        />
      ) : (
        <main className="viewer empty">
          <p>
            {slides.data?.length === 0
              ? 'Upload a field image to see its cells here.'
              : slides.error || status.error
                ? 'Slides could not be loaded.'
                : status.data
                  ? `${status.data.externalSampleId} has no fields yet. Upload an image with this sample ID to add one.`
                  : 'Loading slide'}
          </p>
        </main>
      )}
      <aside className="inspector" aria-label="Inspector">
        <div className="inspector-scroll">
          {slideId && <Hemogram summary={summary.data} error={summary.error} />}
          {cell ? (
            <>
              <SelectedCell cell={cell} previewClass={previewClass} />
              <SimilarStrip
                cells={strip.current.cells}
                cellClass={strip.current.cellClass ?? cell.cellClass}
                error={similar.error}
                checked={picked}
                stale={stale}
                previewClass={previewClass}
                readOnly={locked}
                busy={saving}
                onChange={setChecked}
              />
            </>
          ) : (
            <p className="quiet">Cell measurements and similar cells appear here once a field has detected cells.</p>
          )}
        </div>
        {cell && (
          <ReclassifyForm
            scope={scope}
            newClass={newClass}
            reviewer={reviewer}
            saving={saving}
            loading={fieldCells.pending || similar.pending}
            locked={locked}
            notice={notice}
            onClass={setNewClass}
            onReviewer={setReviewer}
            onApply={apply}
            onUndo={notice?.undo && (() => undo(notice.undo!))}
          />
        )}
      </aside>
    </div>
  );
}

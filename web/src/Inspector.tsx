import { useEffect, useRef, useState, type CSSProperties } from 'react';
import type { FieldCell, SimilarCell, SlideSummary } from './api.ts';
import { classSign, REVIEWABLE } from './classes.ts';
import { cropAround } from './geometry.ts';
import { useImage } from './images.ts';
import { isReviewerValid } from './review.ts';

const number = (value: number | null, digits: number, unit = '') =>
  value === null ? 'Not enough cells' : `${value.toFixed(digits)}${unit}`;

export const signStyle = (cellClass: string) => {
  const { color, ink } = classSign(cellClass);
  return { '--sign': color, '--sign-ink': ink } as CSSProperties;
};

export function Hemogram({ summary, error }: { summary?: SlideSummary; error?: string }) {
  return (
    <section className="hemogram">
      <h2>Hemogram</h2>
      {error && <p role="alert" className="form-error">{error}</p>}
      {!summary && !error && <p className="quiet">Loading counts</p>}
      {summary?.totalCells === 0 && <p className="quiet">No cells counted on this slide.</p>}
      {summary && summary.totalCells > 0 && (
        <>
          <table>
            <thead>
              <tr>
                <th scope="col">Class</th>
                <th scope="col">Cells</th>
                <th scope="col">% of all</th>
                <th scope="col">% of white</th>
              </tr>
            </thead>
            <tbody>
              {summary.differential.map((row) => (
                <tr key={row.cellClass}>
                  <th scope="row">
                    <span className="code" style={signStyle(row.cellClass)}>{classSign(row.cellClass).code}</span>
                    {classSign(row.cellClass).name}
                  </th>
                  <td>{row.count}</td>
                  <td>{row.percentOfCells.toFixed(1)}</td>
                  <td>{row.percentOfWhiteCells?.toFixed(1) ?? <span className="quiet">n/a</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <dl className="pair">
            <div>
              <dt>Median red cell area</dt>
              <dd>{number(summary.rbcSize.medianAreaUm2, 1, ' µm²')}</dd>
            </div>
            <div>
              <dt>Red cell area variation (CV)</dt>
              <dd>{number(summary.rbcSize.coefficientOfVariationPercent, 1, '%')}</dd>
            </div>
          </dl>
          <p className="quiet">Counted in {summary.totalCells} detected cells on this slide, not a full blood count.</p>
        </>
      )}
    </section>
  );
}

export function SelectedCell({ cell, previewClass }: { cell: FieldCell; previewClass: string }) {
  const shown = previewClass || cell.cellClass;
  const predicted = `Model predicted ${classSign(cell.predictedClass).name}, ${Math.round(cell.confidence * 100)}% confidence`;
  return (
    <section>
      <h2 className="visually-hidden">Selected cell</h2>
      <div className="class-sign" style={signStyle(shown)}>
        <span className="class-code" aria-hidden="true">{classSign(shown).code}</span>
        <div>
          <strong>{classSign(shown).name}</strong>
          <span>{previewClass ? `Not applied yet. Now ${classSign(cell.cellClass).name}` : predicted}</span>
        </div>
      </div>
      <dl className="morphometry">
        <div>
          <dt>Area</dt>
          <dd>{cell.areaUm2.toFixed(1)} µm²</dd>
        </div>
        <div>
          <dt title="How round the outline is. 1.00 is a perfect circle."><abbr>Circularity</abbr></dt>
          <dd>{cell.circularity.toFixed(2)}</dd>
        </div>
        <div>
          <dt title="Nucleus area divided by the area of the whole cell."><abbr>N:C ratio</abbr></dt>
          <dd>{cell.ncRatio.toFixed(2)}</dd>
        </div>
      </dl>
      <p className="quiet model">Model {cell.modelVersion}</p>
    </section>
  );
}

const THUMB = 80;

function CellThumbnail({ cell }: { cell: SimilarCell }) {
  const ref = useRef<HTMLCanvasElement>(null);
  const image = useImage(cell.fieldId);

  useEffect(() => {
    const canvas = ref.current!;
    const ratio = window.devicePixelRatio || 1;
    canvas.width = canvas.height = THUMB * ratio;
    if (!image) return;
    const { x, y, side } = cropAround(cell, { width: image.naturalWidth, height: image.naturalHeight });
    canvas.getContext('2d')!.drawImage(image, x, y, side, side, 0, 0, canvas.width, canvas.height);
  }, [image, cell.x1, cell.y1, cell.x2, cell.y2]);

  return <canvas ref={ref} aria-hidden="true" />;
}

interface SimilarProps {
  cells?: SimilarCell[];
  cellClass: string;
  error?: string;
  checked: ReadonlySet<string>;
  stale: ReadonlySet<string>;
  previewClass: string;
  readOnly: boolean;
  busy: boolean;
  onChange: (checked: Set<string>) => void;
}

export function SimilarStrip(props: SimilarProps) {
  const { cells, cellClass, error, checked, readOnly, busy, onChange } = props;
  const same = cells?.filter((cell) => cell.cellClass === cellClass) ?? [];
  const others = cells?.filter((cell) => cell.cellClass !== cellClass) ?? [];
  // cells of other classes must only be picked one by one
  const selectable = same.filter((cell) => !readOnly && !cell.slideSignedOff);
  const name = classSign(cellClass).name;

  return (
    <section inert={busy}>
      <div className="heading-row">
        <h2>Similar cells</h2>
        {checked.size > 0 ? (
          <button type="button" onClick={() => onChange(new Set())}>Clear {checked.size}</button>
        ) : (
          selectable.length > 0 && (
            <button type="button" onClick={() => onChange(new Set(selectable.map((cell) => cell.id)))}>
              Select {selectable.length} of same class
            </button>
          )
        )}
      </div>
      {error && <p role="alert" className="form-error">{error}</p>}
      {!cells && !error && <p className="quiet">Finding similar cells</p>}
      {cells?.length === 0 && <p className="quiet">No similar cells from this model version.</p>}
      {same.length > 0 && <Strip {...props} cells={same} label={`Similar cells, class ${name}`} />}
      {others.length > 0 && (
        <>
          {same.length === 0 && <p className="quiet">None of the similar cells is classed as {name}.</p>}
          {/* opens by itself when it holds a selected cell, so nothing in a batch stays hidden */}
          <details className="others" open={others.some((cell) => checked.has(cell.id))}>
            <summary>Other classes ({others.length})</summary>
            <Strip {...props} cells={others} label="Similar cells of other classes" />
          </details>
        </>
      )}
    </section>
  );
}

function Strip(props: SimilarProps & { cells: SimilarCell[]; label: string }) {
  const { cells, label, checked, stale, previewClass, readOnly, onChange } = props;

  function toggle(id: string) {
    const next = new Set(checked);
    if (!next.delete(id)) next.add(id);
    onChange(next);
  }

  return (
    <ul className="strip" tabIndex={0} aria-label={`${label}, most similar first`}>
      {cells.map((cell) => {
        const isChecked = checked.has(cell.id);
        const shown = isChecked && previewClass ? previewClass : cell.cellClass;
        const match = `${(cell.similarity * 100).toFixed(1)}%`;
        const note = [stale.has(cell.id) && 'changed since loaded', cell.slideSignedOff && 'signed off'];
        return (
          <li key={cell.id}>
            <label className="thumb" data-stale={stale.has(cell.id) || undefined}>
              <CellThumbnail cell={cell} />
              <span className="thumb-row">
                <input
                  type="checkbox"
                  checked={isChecked}
                  disabled={readOnly || cell.slideSignedOff}
                  onChange={() => toggle(cell.id)}
                  aria-label={[
                    `${classSign(cell.cellClass).name}, ${match} similar, slide ${cell.externalSampleId}`,
                    ...note.filter(Boolean),
                  ].join(', ')}
                />
                <span className="code" style={signStyle(shown)}>{classSign(shown).code}</span>
              </span>
              <span className="match">{stale.has(cell.id) ? 'Changed' : cell.slideSignedOff ? 'Signed off' : match}</span>
              <span className="slide-name" title={cell.externalSampleId}>{cell.externalSampleId}</span>
            </label>
          </li>
        );
      })}
    </ul>
  );
}

interface ReclassifyProps {
  scope: string;
  newClass: string;
  reviewer: string;
  saving: boolean;
  loading: boolean;
  locked: boolean;
  notice: { kind: 'success' | 'error'; text: string } | null;
  onClass: (cellClass: string) => void;
  onReviewer: (reviewer: string) => void;
  onApply: () => void;
  onUndo?: () => void;
}

export function ReclassifyForm(props: ReclassifyProps) {
  const { scope, newClass, reviewer, saving, loading, locked, notice } = props;
  const reviewerValid = isReviewerValid(reviewer);
  // a name is not wrong while it is still being typed
  const [reviewerLeft, setReviewerLeft] = useState(false);
  const missing = [
    !newClass && 'choose a new class',
    // the length only fits on the hint's single line once the class is chosen
    !reviewerValid && `enter a reviewer name${newClass ? ' of at least 2 characters' : ''}`,
  ]
    .filter(Boolean)
    .join(' and ');

  // the button that was pressed is gone or disabled after a save, which would send keyboard users back to the page start
  const noticeRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const focused = document.activeElement;
    if (!saving && (focused === document.body || focused?.matches(':disabled'))) {
      noticeRef.current?.focus({ preventScroll: true });
    }
  }, [saving]);

  return (
    <form
      className="reclassify"
      onSubmit={(event) => {
        event.preventDefault();
        props.onApply();
      }}
    >
      <div aria-live="polite">
        {notice && (
          <div ref={noticeRef} tabIndex={-1} className={`notice ${notice.kind}`}>
            <p>{notice.text}</p>
            {props.onUndo && (
              <button type="button" disabled={saving || loading} onClick={props.onUndo}>
                Undo
              </button>
            )}
          </div>
        )}
      </div>
      {locked ? (
        notice?.kind !== 'error' && <p className="quiet">This slide is signed off, so its cells can no longer be changed.</p>
      ) : (
        <>
          <div className="controls">
            <label>
              New class
              <select value={newClass} required disabled={saving} onChange={(event) => props.onClass(event.target.value)}>
                <option value="">Choose a class</option>
                {Object.entries(REVIEWABLE).map(([value, { name }]) => (
                  <option key={value} value={value}>{name}</option>
                ))}
              </select>
            </label>
            <label>
              Reviewer
              <input
                value={reviewer}
                required
                readOnly={saving}
                aria-invalid={reviewerLeft && reviewer !== '' && !reviewerValid}
                aria-describedby="reclassify-hint"
                maxLength={128}
                autoComplete="name"
                onFocus={() => setReviewerLeft(false)}
                onBlur={() => setReviewerLeft(true)}
                onChange={(event) => props.onReviewer(event.target.value)}
              />
            </label>
          </div>
          <button type="submit" className="primary" disabled={saving || loading || missing !== ''}>
            {saving ? 'Updating cells' : `Reclassify ${scope}`}
          </button>
          <p id="reclassify-hint" className="quiet">
            {missing && `${missing[0]!.toUpperCase()}${missing.slice(1)}.`}
          </p>
        </>
      )}
    </form>
  );
}

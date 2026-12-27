import { useEffect, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';
import type { FieldCell } from './api.ts';
import { classSign } from './classes.ts';
import { cellAt, fitView, zoomAt, type Size, type View } from './geometry.ts';
import { useImage } from './images.ts';

const DRAG_THRESHOLD = 4;
const HALO = '#1e293b';
// the accent from styles.css; the wide white halo sets it apart from every class color
const SELECTED = '#1f5f99';

interface Props {
  fieldId: string;
  title: string;
  cells: FieldCell[];
  selectedId?: string;
  marked: ReadonlySet<string>;
  previewClass: string;
  message?: string;
  busy: boolean;
  onSelect: (cellId: string) => void;
}

export function Viewer(props: Props) {
  const { fieldId, title, cells, selectedId, marked, previewClass, message, busy, onSelect } = props;
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const [area, setArea] = useState<Size>({ width: 0, height: 0 });
  // null means "fit to the area", so resizing keeps the image fitted until the user zooms
  const [custom, setCustom] = useState<View | null>(null);
  const [showBoxes, setShowBoxes] = useState(true);
  const drag = useRef<{ x: number; y: number; view: View; moved: boolean } | null>(null);
  const image = useImage(fieldId);

  const fitted = image && area.width > 0 ? fitView({ width: image.naturalWidth, height: image.naturalHeight }, area) : null;
  const view = custom ?? fitted;

  useEffect(() => {
    const canvas = canvasRef.current!;
    const observer = new ResizeObserver(([entry]) => {
      const { width, height } = entry!.contentRect;
      setArea({ width, height });
    });
    observer.observe(canvas);
    return () => observer.disconnect();
  }, []);

  useEffect(() => {
    const canvas = canvasRef.current!;
    const ratio = window.devicePixelRatio || 1;
    canvas.width = Math.round(area.width * ratio);
    canvas.height = Math.round(area.height * ratio);
    const context = canvas.getContext('2d')!;
    context.scale(ratio, ratio);
    if (!image || !view) return;

    context.imageSmoothingEnabled = view.scale < 4;
    context.drawImage(image, view.x, view.y, image.naturalWidth * view.scale, image.naturalHeight * view.scale);
    if (!showBoxes) return;

    // the selected box is drawn last, so neighbors never cover it
    const ordered = [...cells].sort((a, b) => Number(a.id === selectedId) - Number(b.id === selectedId));
    for (const cell of ordered) {
      const selected = cell.id === selectedId;
      const highlighted = selected || marked.has(cell.id);
      const sign = classSign(highlighted && previewClass ? previewClass : cell.cellClass);
      const x = cell.x1 * view.scale + view.x;
      const y = cell.y1 * view.scale + view.y;
      const width = (cell.x2 - cell.x1) * view.scale;
      const height = (cell.y2 - cell.y1) * view.scale;

      context.lineWidth = highlighted ? 8 : 3;
      context.strokeStyle = highlighted ? '#ffffff' : HALO;
      context.strokeRect(x, y, width, height);
      context.lineWidth = highlighted ? 3.5 : 1.75;
      context.strokeStyle = highlighted ? SELECTED : sign.color;
      context.strokeRect(x, y, width, height);

      if (width >= 30 || highlighted) {
        context.fillStyle = sign.color;
        context.fillRect(x, y, 24, 17);
        context.fillStyle = sign.ink;
        context.font = '700 12px "Overpass Variable", sans-serif';
        context.textBaseline = 'middle';
        context.textAlign = 'center';
        context.fillText(sign.code, x + 12, y + 9.5);
      }
    }
  }, [image, view?.scale, view?.x, view?.y, area, cells, selectedId, marked, previewClass, showBoxes]);

  function zoom(factor: number, x = area.width / 2, y = area.height / 2) {
    if (view && fitted) setCustom(zoomAt(view, factor, x, y, fitted.scale / 2));
  }

  // react registers wheel listeners as passive, which cannot stop the page from scrolling
  const zoomRef = useRef(zoom);
  zoomRef.current = zoom;
  useEffect(() => {
    const canvas = canvasRef.current!;
    const onWheel = (event: WheelEvent) => {
      event.preventDefault();
      zoomRef.current(Math.exp(-event.deltaY * 0.0015), event.offsetX, event.offsetY);
    };
    canvas.addEventListener('wheel', onWheel, { passive: false });
    return () => canvas.removeEventListener('wheel', onWheel);
  }, []);

  function step(direction: 1 | -1) {
    if (cells.length === 0) return;
    const index = cells.findIndex((cell) => cell.id === selectedId);
    const next = index < 0 ? 0 : (index + direction + cells.length) % cells.length;
    onSelect(cells[next]!.id);
  }

  function onKeyDown(event: KeyboardEvent) {
    const actions: Record<string, () => void> = {
      ArrowRight: () => step(1),
      ArrowLeft: () => step(-1),
      '+': () => zoom(1.25),
      '=': () => zoom(1.25),
      '-': () => zoom(0.8),
      '0': () => setCustom(null),
    };
    const action = event.ctrlKey || event.metaKey || event.altKey ? undefined : actions[event.key];
    if (action) {
      event.preventDefault();
      action();
    }
  }

  function onPointerDown(event: PointerEvent<HTMLCanvasElement>) {
    if (!view || event.button !== 0) return;
    event.currentTarget.setPointerCapture(event.pointerId);
    drag.current = { x: event.clientX, y: event.clientY, view, moved: false };
  }

  function onPointerMove(event: PointerEvent<HTMLCanvasElement>) {
    const start = drag.current;
    if (!start) {
      const { offsetX, offsetY } = event.nativeEvent;
      const over = view && showBoxes && cellAt(cells, view, offsetX, offsetY);
      event.currentTarget.style.cursor = over ? 'pointer' : 'grab';
      return;
    }
    const dx = event.clientX - start.x;
    const dy = event.clientY - start.y;
    start.moved ||= Math.hypot(dx, dy) > DRAG_THRESHOLD;
    if (start.moved) {
      event.currentTarget.style.cursor = 'grabbing';
      setCustom({ ...start.view, x: start.view.x + dx, y: start.view.y + dy });
    }
  }

  function onPointerUp(event: PointerEvent<HTMLCanvasElement>) {
    const start = drag.current;
    drag.current = null;
    if (!start || start.moved || !showBoxes) return;
    const hit = cellAt(cells, start.view, event.nativeEvent.offsetX, event.nativeEvent.offsetY);
    if (hit) onSelect(hit.id);
  }

  const selectedIndex = cells.findIndex((cell) => cell.id === selectedId);
  const selected = cells[selectedIndex];

  return (
    <main className="viewer" inert={busy}>
      <div className="toolbar">
        <h2>{title}</h2>
        <div className="group">
          <button type="button" onClick={() => step(-1)} disabled={cells.length === 0}>
            Previous
          </button>
          <span className="position">
            {cells.length === 0 ? 'No cells' : `Cell ${selectedIndex + 1} of ${cells.length}`}
          </span>
          <button type="button" onClick={() => step(1)} disabled={cells.length === 0}>
            Next
          </button>
        </div>
        <div className="group">
          <button type="button" onClick={() => zoom(0.8)} disabled={!view} aria-label="Zoom out">
            <svg viewBox="0 0 16 16" aria-hidden="true"><path d="M3 8h10" /></svg>
          </button>
          <span className="position zoom">{view ? `${Math.round(view.scale * 100)}%` : ''}</span>
          <button type="button" onClick={() => zoom(1.25)} disabled={!view} aria-label="Zoom in">
            <svg viewBox="0 0 16 16" aria-hidden="true"><path d="M3 8h10M8 3v10" /></svg>
          </button>
          <button type="button" onClick={() => setCustom(null)} disabled={!view}>
            Fit
          </button>
        </div>
        <label className="toggle">
          <input type="checkbox" checked={showBoxes} onChange={(event) => setShowBoxes(event.target.checked)} />
          Cell boxes
        </label>
      </div>
      <div className="stage">
        <canvas
          ref={canvasRef}
          tabIndex={0}
          role="application"
          aria-label="Smear image. Left and right arrows step through cells, plus and minus zoom, zero fits the image."
          onKeyDown={onKeyDown}
          onPointerDown={onPointerDown}
          onPointerMove={onPointerMove}
          onPointerUp={onPointerUp}
          onPointerCancel={() => (drag.current = null)}
        />
        {image === null ? (
          <p className="stage-message" role="alert">The image for this field could not be loaded. {message}</p>
        ) : image === undefined ? (
          <p className="stage-message">Loading image</p>
        ) : (
          message && <p className="stage-message">{message}</p>
        )}
      </div>
      <p className="visually-hidden" aria-live="polite">
        {selected && `${classSign(selected.cellClass).name} selected, cell ${selectedIndex + 1} of ${cells.length}`}
      </p>
    </main>
  );
}

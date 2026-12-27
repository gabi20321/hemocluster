import { useState, type FormEvent } from 'react';
import {
  ApiError,
  uploadField,
  type FieldJobStatus,
  type SlideListItem,
  type SlideStatus,
  type UploadResult,
  type User,
} from './api.ts';
import { DownloadButton } from './DownloadButton.tsx';
import { jobLabel } from './review.ts';
import { ROLE_LABELS, Users } from './Users.tsx';

const SLIDE_LABELS: Record<SlideStatus, string> = {
  QUEUED: 'Queued',
  PROCESSING: 'Processing',
  REVIEW_REQUIRED: 'Ready for review',
  SIGNED_OFF: 'Signed off',
};

interface Props {
  user: User;
  slides?: SlideListItem[];
  error?: string;
  slideId?: string;
  slideStatus?: SlideStatus;
  fields: FieldJobStatus[];
  fieldId?: string;
  canReview: boolean;
  busy: boolean;
  onSlide: (slideId: string) => void;
  onField: (fieldId: string) => void;
  onUploaded: (result: UploadResult) => void;
  onRetry: () => void;
  onLogout: () => void;
}

export function Sidebar(props: Props) {
  const { slides, error, slideId, slideStatus, fields, fieldId } = props;
  return (
    <aside className="sidebar" inert={props.busy}>
      <header>
        <h1>HemoCluster</h1>
        {props.user.role === 'ADMIN' && <Users username={props.user.username} />}
      </header>
      <nav aria-label="Slides and fields">
        <h2>Slides</h2>
        {error && (
          <div className="rail-error" role="alert">
            <p>{error}</p>
            <button type="button" onClick={props.onRetry}>Try again</button>
          </div>
        )}
        {!slides && !error && <p className="quiet">Loading slides</p>}
        {slides?.length === 0 && <p className="quiet">No slides yet.{props.canReview && ' Upload a field image below to create one.'}</p>}
        <ul>
          {slides?.map((slide) => {
            const open = slide.slideId === slideId;
            return (
              <li key={slide.slideId}>
                <button
                  type="button"
                  className="slide"
                  aria-current={open || undefined}
                  onClick={() => props.onSlide(slide.slideId)}
                >
                  <strong>{slide.externalSampleId}</strong>
                  <span>
                    {SLIDE_LABELS[(open && slideStatus) || slide.status]}, {slide.fieldCount}{' '}
                    {slide.fieldCount === 1 ? 'field' : 'fields'}
                  </span>
                </button>
                {open && (
                  <ul className="fields">
                    {fields.map((field, index) => (
                      <li key={field.fieldId}>
                        <button
                          type="button"
                          aria-current={field.fieldId === fieldId || undefined}
                          onClick={() => props.onField(field.fieldId)}
                        >
                          <span>Field {index + 1}</span>
                          <span className="job">{jobLabel(field)}</span>
                        </button>
                      </li>
                    ))}
                  </ul>
                )}
              </li>
            );
          })}
        </ul>
      </nav>
      {props.canReview && <UploadForm onUploaded={props.onUploaded} />}
      {props.canReview && <TrainingExport />}
      <div className="account">
        <p>
          <strong title={props.user.username}>{props.user.username}</strong>
          <span>{ROLE_LABELS[props.user.role]}</span>
        </p>
        <button type="button" onClick={props.onLogout}>Log out</button>
      </div>
    </aside>
  );
}

function TrainingExport() {
  const [signedOffOnly, setSignedOffOnly] = useState(false);
  return (
    <details className="drawer">
      <summary>Export training data</summary>
      <div className="drawer-content">
        <p>Every cell a person has reviewed, with the model's prediction, as JSONL.</p>
        <label className="toggle">
          <input type="checkbox" checked={signedOffOnly} onChange={(event) => setSignedOffOnly(event.target.checked)} />
          Signed-off slides only
        </label>
        <DownloadButton
          key={String(signedOffOnly)}
          path={`/exports/active-learning?signedOffOnly=${signedOffOnly}`}
          fileName={`hemocluster-training-data${signedOffOnly ? '-signed-off' : ''}.jsonl`}
          label="Download JSONL"
          busyLabel="Preparing file"
          emptyText={
            signedOffOnly
              ? 'Nothing to export: no signed-off slide has reviewed cells yet.'
              : 'Nothing to export yet: no cell has been reviewed.'
          }
          className="primary"
        />
      </div>
    </details>
  );
}

function UploadForm({ onUploaded }: { onUploaded: (result: UploadResult) => void }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<ApiError | null>(null);
  const [duplicate, setDuplicate] = useState(false);

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    const form = event.currentTarget;
    setBusy(true);
    setError(null);
    setDuplicate(false);
    try {
      const result = await uploadField(new FormData(form));
      form.reset();
      setDuplicate(result.alreadyUploaded);
      onUploaded(result);
    } catch (failure) {
      setError(failure as ApiError);
    } finally {
      setBusy(false);
    }
  }

  return (
    <details className="drawer">
      <summary>Upload a field image</summary>
      <form className="drawer-content" onSubmit={submit}>
        <label>
          Sample ID
          <input name="externalSampleId" required maxLength={128} autoComplete="off" />
        </label>
        <label>
          Scale, µm per pixel
          <input name="umPerPixel" type="number" required min="0.000001" step="any" />
        </label>
        <label>
          PNG or JPEG, up to 20 MB
          <input name="file" type="file" required accept=".png,.jpg,.jpeg" />
        </label>
        {error && <p role="alert" className="form-error">{error.message}</p>}
        <div role="status">{duplicate && <p>This image was already uploaded.</p>}</div>
        <button type="submit" className="primary" disabled={busy}>
          {busy ? 'Uploading' : 'Upload image'}
        </button>
      </form>
    </details>
  );
}

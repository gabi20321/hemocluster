import { useRef, useState } from 'react';
import { getIntegrity, signOffSlide, type ApiError, type SlideIntegrity, type SlideStatusResponse } from './api.ts';

const formatTime = (value: string) =>
  new Date(value).toLocaleString('en-GB', { dateStyle: 'medium', timeStyle: 'short' });

interface Props {
  slide: SlideStatusResponse;
  canSign: boolean;
  onSigned: () => void;
}

/** The sign-off of a slide that is ready, or the signature and its check on one that is signed off. */
export function SignOff({ slide, canSign, onSigned }: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [integrity, setIntegrity] = useState<SlideIntegrity>();
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);

  const signedOff = slide.status === 'SIGNED_OFF';
  if (!signedOff && !(canSign && slide.status === 'REVIEW_REQUIRED')) return null;

  async function check() {
    setBusy(true);
    setError('');
    setIntegrity(undefined);
    try {
      setIntegrity(await getIntegrity(slide.slideId));
    } catch (failure) {
      setError((failure as Error).message);
    } finally {
      setBusy(false);
    }
  }

  async function sign(stateHash: string) {
    setBusy(true);
    setError('');
    try {
      await signOffSlide(slide.slideId, stateHash);
      setIntegrity(undefined);
      dialog.current?.close();
      onSigned();
    } catch (failure) {
      const problem = failure as ApiError;
      if (problem.problem?.code === 'SLIDE_CHANGED') {
        await check();
        setError('The slide changed while this was open. The numbers above are up to date now, so check them again.');
      } else {
        setError(problem.message);
      }
    } finally {
      setBusy(false);
    }
  }

  const open = integrity?.status === 'NOT_SIGNED' ? integrity : undefined;
  const unreviewed = open ? open.cellCount - open.reviewedCellCount : 0;

  return (
    <>
      {/* one button for both states, so the focus returns to it after signing */}
      <button
        type="button"
        onClick={() => {
          if (!signedOff) dialog.current?.showModal();
          check();
        }}
      >
        {signedOff ? 'Check integrity' : 'Sign off slide'}
      </button>
      {signedOff && (
        <div className="signature">
          <p>
            {slide.signedBy && slide.signedAt
              ? `Signed off by ${slide.signedBy} on ${formatTime(slide.signedAt)}.`
              : 'Signed off, but the signature is missing.'}
          </p>
          <div role="status">
            {busy && <p className="quiet">Checking</p>}
            {integrity?.status === 'VALID' && (
              <p className="notice success">
                <span>
                  Nothing changed since the sign-off.{' '}
                  <span className="hash" title={integrity.stateHash}>SHA-256 {integrity.stateHash.slice(0, 12)}…</span>
                </span>
              </p>
            )}
            {integrity?.status === 'MISMATCH' && (
              <p className="notice error">This slide no longer matches what was signed. Its data was changed outside the app.</p>
            )}
            {error && <p className="form-error">{error}</p>}
          </div>
        </div>
      )}
      <dialog ref={dialog} aria-labelledby="sign-off-title">
        <h2 id="sign-off-title">Sign off {slide.externalSampleId}?</h2>
        {open ? (
          <p>
            {open.reviewedCellCount} of {open.cellCount} cells were reviewed.
            {unreviewed > 0 && ` The other ${unreviewed} keep the class the model predicted.`}
          </p>
        ) : (
          busy && <p className="quiet">Checking the slide</p>
        )}
        <p>After this, nobody can change the slide or add images to it. A sign-off cannot be undone.</p>
        {error && !signedOff && <p role="alert" className="form-error">{error}</p>}
        <div className="actions">
          <button type="button" onClick={() => dialog.current?.close()}>Cancel</button>
          <button type="button" className="primary" disabled={busy || !open} onClick={() => sign(open!.stateHash)}>
            Sign off slide
          </button>
        </div>
      </dialog>
    </>
  );
}

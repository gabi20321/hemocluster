import { useEffect, useRef, useState } from 'react';
import { download } from './api.ts';

interface Props {
  path: string;
  fileName: string;
  label: string;
  busyLabel: string;
  /** Shown instead of saving an empty file. */
  emptyText?: string;
  className?: string;
}

/** Saves a file, or says why that did not work. */
export function DownloadButton({ path, fileName, label, busyLabel, emptyText, className }: Props) {
  const running = useRef<AbortController>(null);
  const [busy, setBusy] = useState(false);
  const [empty, setEmpty] = useState(false);
  const [error, setError] = useState('');

  // nothing is saved any more once the button is gone, for example after a logout
  useEffect(() => () => running.current?.abort(), []);

  async function start() {
    if (busy) return;
    const controller = new AbortController();
    running.current = controller;
    setBusy(true);
    setEmpty(false);
    setError('');
    try {
      const saved = await download(path, fileName, controller.signal);
      setEmpty(!saved);
    } catch (failure) {
      if (!controller.signal.aborted) setError((failure as Error).message);
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      {/* not disabled while busy, because that would drop the keyboard focus */}
      <button type="button" className={className} aria-disabled={busy} onClick={start}>
        {busy ? busyLabel : label}
      </button>
      {error && <p role="alert" className="form-error download-message">{error}</p>}
      {empty && emptyText && <p role="status" className="download-message">{emptyText}</p>}
    </>
  );
}

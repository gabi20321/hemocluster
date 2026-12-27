import { useEffect, useState } from 'react';
import { imageUrl } from './api.ts';

const cache = new Map<string, Promise<HTMLImageElement>>();

function loadImage(fieldId: string): Promise<HTMLImageElement> {
  let loading = cache.get(fieldId);
  if (!loading) {
    const image = new Image();
    image.src = imageUrl(fieldId);
    loading = image.decode().then(() => image);
    // a failed load must be retried on the next use
    loading.catch(() => cache.delete(fieldId));
    cache.set(fieldId, loading);
  }
  return loading;
}

/** Undefined while loading, null when the image is missing or unreadable. */
export function useImage(fieldId: string | undefined): HTMLImageElement | null | undefined {
  const [state, setState] = useState<{ fieldId?: string; image?: HTMLImageElement | null }>({});
  useEffect(() => {
    if (!fieldId) return;
    let active = true;
    loadImage(fieldId).then(
      (image) => active && setState({ fieldId, image }),
      () => active && setState({ fieldId, image: null }),
    );
    return () => {
      active = false;
    };
  }, [fieldId]);
  return state.fieldId === fieldId ? state.image : undefined;
}

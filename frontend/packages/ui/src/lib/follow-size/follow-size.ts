import { DestroyRef, afterNextRender, inject } from '@angular/core';

/** What an element measures, to the pixel. */
export interface DrawnSize {
  readonly width: number;
  readonly height: number;
}

/**
 * Follows the size an element is drawn at, for a drawing cut for the shape it has: `resized`
 * is called once it is first measured, then at each change, with no call for an element not
 * drawn (no width or no height). It stops with the component. To call where `inject` can be,
 * as a component is made. Where the browser cannot measure, nothing is called, and the drawing
 * keeps the size it assumes.
 */
export function followSize(
  element: () => HTMLElement | undefined,
  resized: (size: DrawnSize) => void,
): void {
  const destroyed = inject(DestroyRef);
  afterNextRender(() => {
    const drawn = element();
    if (!drawn || typeof ResizeObserver === 'undefined') return;
    const observer = new ResizeObserver(([entry]) => {
      const { width, height } = entry?.contentRect ?? { width: 0, height: 0 };
      if (width > 0 && height > 0)
        resized({ width: Math.round(width), height: Math.round(height) });
    });
    observer.observe(drawn);
    destroyed.onDestroy(() => observer.disconnect());
  });
}

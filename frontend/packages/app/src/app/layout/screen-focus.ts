import { DestroyRef, type Injector, afterNextRender } from '@angular/core';
import { notifyManager } from '@tanstack/angular-query';

/**
 * Puts the focus on a screen's `main`, which is focusable only for that moment: once the focus
 * leaves it, it is no longer. A `main` that stayed focusable would take the focus of every click
 * on plain text inside the screen (the browser focuses the nearest focusable ancestor), and a
 * menu open in it would see the focus leave and close under the click. Where the way back
 * restores the scroll, it stays: the focus does not scroll to the top.
 */
export function focusScreen(main: HTMLElement | null | undefined): void {
  if (!main) return;
  main.setAttribute('tabindex', '-1');
  main.addEventListener('blur', () => main.removeAttribute('tabindex'), { once: true });
  main.focus({ preventScroll: true });
}

/**
 * Hands the focus over once the control that held it left the screen: to the first control these
 * selectors find in `host`, or to the screen itself. A focus the visitor moved meanwhile stays
 * where it is.
 */
export function handFocusOver(host: HTMLElement, injector: Injector, ...selectors: string[]): void {
  // Asked for at once: an environment injector that is destroyed meanwhile refuses to give it.
  const destroyRef = injector.get(DestroyRef);
  // A mutation ends before the queries it asked again are told to the screen: drawn at once, the
  // control would still be there, and its focus lost right after.
  notifyManager.schedule(() => {
    if (destroyRef.destroyed) return;
    afterNextRender(
      () => {
        const { activeElement, body } = host.ownerDocument;
        if (activeElement && activeElement !== body) return;
        const next = selectors
          .map((selector) => host.querySelector<HTMLElement>(selector))
          .find((each) => each !== null);
        if (next) next.focus();
        else focusScreen(host.closest('main'));
      },
      { injector },
    );
  });
}

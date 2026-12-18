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
 * Moves the focus once the screen has drawn what was just answered. An answer ends before the
 * queries are told to the screen: moved at once, the focus would go to a control about to leave.
 */
export function focusOnceDrawn(injector: Injector, move: () => void): void {
  // Asked for at once: an environment injector that is destroyed meanwhile refuses to give it.
  const destroyRef = injector.get(DestroyRef);
  notifyManager.schedule(() => {
    if (!destroyRef.destroyed) afterNextRender(move, { injector });
  });
}

/**
 * Hands the focus over once the control that held it left the screen: to the first control these
 * selectors find in `host`, or to the screen itself. A focus the visitor moved meanwhile stays
 * where it is.
 */
export function handFocusOver(host: HTMLElement, injector: Injector, ...selectors: string[]): void {
  focusOnceDrawn(injector, () => {
    const { activeElement, body } = host.ownerDocument;
    if (activeElement && activeElement !== body) return;
    const next = selectors
      .map((selector) => host.querySelector<HTMLElement>(selector))
      .find((each) => each !== null);
    if (next) next.focus();
    else focusScreen(host.closest('main'));
  });
}

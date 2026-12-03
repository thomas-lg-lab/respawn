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

import { Component, ElementRef, inject, signal } from '@angular/core';

/**
 * A sheet that rises from the foot of a phone's screen over the page, on the native `<dialog>`:
 * the page behind it is out of reach, Escape closes it and the focus goes back to what opened it.
 * What it holds is made as it opens and dropped as it closes. A press outside closes it too.
 * Name it with `aria-label` or `aria-labelledby`:
 *
 *     <dialog rsSheet #sheet="rsSheet" aria-labelledby="…">
 *       @if (sheet.shown()) { … }
 *     </dialog>
 */
@Component({
  selector: 'dialog[rsSheet]',
  exportAs: 'rsSheet',
  host: {
    // The focus goes to the sheet, which says its name, rather than to its first button.
    autofocus: '',
    tabindex: '-1',
    '(close)': 'onClose()',
    '(pointerdown)': 'onPointerDown($event)',
    '(click)': 'onClick($event)',
  },
  template: `<ng-content />`,
  styleUrl: './sheet.css',
})
export class Sheet {
  private readonly host = inject<ElementRef<HTMLDialogElement>>(ElementRef).nativeElement;

  private readonly opened = signal(false);
  private pressedOutside = false;
  /** Whether it is open: what it holds is made only then. */
  readonly shown = this.opened.asReadonly();

  open(): void {
    if (this.host.open) return;
    this.opened.set(true);
    this.host.showModal();
  }

  close(): void {
    this.host.close();
  }

  protected onClose(): void {
    this.opened.set(false);
  }

  /** The backdrop is the dialog's own: a press on it lands on the dialog, never on what it holds. */
  protected onPointerDown(event: Event): void {
    this.pressedOutside = event.target === this.host;
  }

  /**
   * A press that began inside and ended on the backdrop (a text selected with the mouse) is a
   * click on the dialog too: only one that began outside closes it.
   */
  protected onClick(event: Event): void {
    if (event.target === this.host && this.pressedOutside) this.close();
  }
}

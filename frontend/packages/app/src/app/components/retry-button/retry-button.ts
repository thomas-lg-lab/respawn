import {
  Component,
  DestroyRef,
  ElementRef,
  EnvironmentInjector,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { focusOnceDrawn, handFocusOver } from '@app/layout/screen-focus';
import { Button } from '@respawn/ui';

/**
 * Asks again for what could not be read. A query that holds no answer takes the button away as
 * soon as it is asked again; one that holds an answer takes it away only once it succeeds, and
 * the button waits meanwhile. Whenever it leaves with the focus, the focus goes to the screen,
 * then to the button that takes its place if asking again failed.
 */
@Component({
  selector: 'rs-retry-button',
  imports: [TranslocoDirective, Button],
  host: { class: 'flex' },
  templateUrl: './retry-button.html',
})
export class RetryButton {
  /** Asks again; settles once the answer or the refusal is there. */
  readonly retry = input.required<() => Promise<unknown>>();

  protected readonly waiting = signal(false);
  protected held = false;

  private readonly button = viewChild.required<string, ElementRef<HTMLElement>>('button', {
    read: ElementRef,
  });
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  /** The component's own injector is destroyed with the button, before the focus is handed over. */
  private readonly injector = inject(EnvironmentInjector);
  private main: HTMLElement | null = null;

  constructor() {
    inject(DestroyRef).onDestroy(() => {
      if (this.held && this.main) handFocusOver(this.main, this.injector);
    });
  }

  /**
   * Some browsers blur a focused button as they remove it: told a moment later, that blur comes
   * after the button was destroyed, and only a visitor who left it counts.
   */
  protected left(): void {
    const button = this.button().nativeElement;
    queueMicrotask(() => (this.held = button.ownerDocument.activeElement === button));
  }

  protected async ask(): Promise<void> {
    if (this.waiting()) return;
    // Safari does not focus a button that is clicked.
    this.button().nativeElement.focus();
    const main = (this.main = this.host.closest('main'));
    const before = new Set(main?.querySelectorAll('[data-retry]'));
    this.waiting.set(true);
    try {
      await this.retry()();
    } finally {
      this.waiting.set(false);
    }
    if (!main) return;
    focusOnceDrawn(this.injector, () => {
      if (main.ownerDocument.activeElement !== main) return;
      const again = [...main.querySelectorAll<HTMLElement>('[data-retry]')];
      again.find((each) => !before.has(each))?.focus();
    });
  }
}

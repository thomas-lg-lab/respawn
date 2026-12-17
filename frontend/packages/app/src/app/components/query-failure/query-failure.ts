import {
  Component,
  DestroyRef,
  ElementRef,
  EnvironmentInjector,
  computed,
  inject,
  input,
  output,
} from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { failureKey } from '@app/errors/failure-message';
import { handFocusOver } from '@app/layout/screen-focus';
import { Banner, Button } from '@respawn/ui';

/**
 * What could not be read, said in the reader's language, and the way to ask for it again. Its
 * banner and its button stand in the screen's own column: the element itself draws no box.
 */
@Component({
  selector: 'rs-query-failure',
  imports: [TranslocoDirective, Banner, Button],
  host: { class: 'contents' },
  templateUrl: './query-failure.html',
})
export class QueryFailure {
  /** The refusal, as the query gave it. */
  readonly error = input.required<unknown>();
  readonly retry = output<void>();

  protected readonly key = computed(() => failureKey(this.error()));

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
  private readonly destroyRef = inject(DestroyRef);
  /** The component's own injector is destroyed with the button, before the focus is handed over. */
  private readonly injector = inject(EnvironmentInjector);

  /**
   * The button leaves as soon as the query asks again when it holds no answer, or only once it
   * succeeds when it holds one: the focus goes to the screen then, not at the press.
   */
  protected ask(): void {
    const main = this.host.closest('main');
    if (main) this.destroyRef.onDestroy(() => handFocusOver(main, this.injector));
    this.retry.emit();
  }
}

import { Component, computed, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { failureKey } from '@app/errors/failure-message';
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
}

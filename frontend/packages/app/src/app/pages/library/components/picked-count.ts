import { Component, computed, input } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { saidCount } from '@app/format/format';

/**
 * How many filters are picked, on the button that opens them: the number is drawn, a sentence is
 * heard. Nothing while none is.
 */
@Component({
  selector: 'rs-picked-count',
  imports: [TranslocoDirective],
  host: { class: 'contents' },
  templateUrl: './picked-count.html',
})
export class PickedCount {
  readonly count = input.required<number>();
  readonly language = input.required<string>();

  protected readonly said = computed(() => saidCount(this.count(), this.language()));
}

import { Component, computed, input } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import type { DeckAnswer } from '../deck';

/**
 * What letting go of a card would say, stamped on it as it leans: none at rest, growing as it
 * leans, popping once letting go would answer. Each answer has its colour and its place on the
 * card. Screen readers hear the answer from its button, not from here.
 */
@Component({
  selector: 'rs-deck-stamp',
  imports: [TranslocoDirective],
  host: {
    'aria-hidden': 'true',
    '[attr.data-stamp]': 'answer()',
    '[style.opacity]': 'shown()',
    '[style.scale]': 'scale()',
  },
  template: `<ng-container *transloco="let t">{{ t('deck.stamp.' + answer()) }}</ng-container>`,
  styleUrl: './deck-stamp.css',
})
export class DeckStamp {
  readonly answer = input.required<DeckAnswer>();
  /** How much of it shows, from 0 to 1. */
  readonly shown = input.required<number>();

  protected readonly scale = computed(() => {
    const shown = this.shown();
    return shown >= 1 ? 1.08 : 0.7 + 0.3 * shown;
  });
}

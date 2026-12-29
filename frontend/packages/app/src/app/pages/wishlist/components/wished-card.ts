import { Component, computed, input } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { type PricePeriod, heroAddress } from '@respawn/data';
import { Button, Cover, Hero, Label, SegmentedBar } from '@respawn/ui';
import { PRICE_BOX, type WishedView, priceLine } from '@app/games/wished-game';
import { GameLink } from '@app/games/game-link';

/** How many steps a feature's gauge has: the strongest feature fills them all. */
const STEPS = 10;

/** The translation function of a template (`*transloco="let t"`). */
type Translate = (key: string, values?: Record<string, unknown>) => string;

/**
 * A wished game's card: its wide image, its price of today against the lowest seen, the prices
 * it had since it is followed, the games already owned that are close to it and were never
 * launched, why it is for the account, and the way to its page.
 */
@Component({
  selector: 'rs-wished-card',
  imports: [GameLink, TranslocoDirective, Button, Cover, Hero, Label, SegmentedBar],
  templateUrl: './wished-card.html',
})
export class WishedCard {
  readonly game = input.required<WishedView>();
  /** The prices it had; none while they are read, or when none was ever read. */
  readonly periods = input<readonly PricePeriod[]>([]);
  /** The moment the chart ends at: now. */
  readonly now = input.required<number>();

  protected readonly steps = STEPS;
  protected readonly box = PRICE_BOX;
  protected readonly hero = computed(() => heroAddress(this.game().id));
  /** The chart, once more than one price was seen: a single one draws a flat line, saying nothing. */
  protected readonly line = computed(() =>
    this.periods().length > 1 ? priceLine(this.periods(), this.now()) : null,
  );

  protected liked(t: Translate, index: number): string {
    const like = this.game().like[index];
    if (!like) return '';
    const name = like.name ?? t('game.unnamed');
    return like.time
      ? t('next.like.game', { name, time: t(like.time.key, { count: like.time.count }) })
      : name;
  }
}

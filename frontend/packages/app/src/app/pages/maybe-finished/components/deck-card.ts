import {
  Component,
  booleanAttribute,
  computed,
  input,
  linkedSignal,
  output,
  signal,
} from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { type LibraryGame, coverAddress } from '@respawn/data';
import { Cover } from '@respawn/ui';
import { formatAgo, formatMoment, saidPlaytime } from '@app/format/format';
import { coverHue } from '@app/games/game-list';
import { type DeckAnswer, SWIPE, swiped, timeScale } from '../deck';

/**
 * One game that may be finished, as a card: its cover and title, its last session, and its time
 * against the length IGDB's players give it, on one scale. Dragged right it says "finished",
 * left "not finished", once far enough ({@link SWIPE}); let go short of it, it comes back. Once
 * answered it stays where it was let go, the screen putting the next card in a new one; refused
 * (`refused`), it comes back. One pointer drags it: a second finger neither moves nor lets it go.
 *
 * Dragging is for a finger or a mouse; the screen's buttons say the same, and "no end" too.
 */
@Component({
  selector: 'rs-deck-card',
  imports: [TranslocoDirective, Cover],
  templateUrl: './deck-card.html',
})
export class DeckCard {
  readonly game = input.required<LibraryGame>();
  /** Its place in the deck, from 1, and how many cards the deck holds. */
  readonly position = input.required<number>();
  readonly total = input.required<number>();
  readonly language = input.required<string>();
  /** The moment "ago" is counted from. */
  readonly now = input.required<number>();
  /** An answer is on its way: the card holds still. */
  readonly busy = input(false, { transform: booleanAttribute });
  /** Its answer was refused: the card comes back, to be answered again. */
  readonly refused = input(false, { transform: booleanAttribute });
  readonly answered = output<DeckAnswer>();

  /** The pointer that drags the card, and where it started, while a drag is going on. */
  private readonly start = signal<{ pointer: number; x: number } | null>(null);
  protected readonly dragging = computed(() => this.start() !== null);
  /**
   * How far the card is dragged, in pixels: kept once let go on an answer, whether it is being sent
   * or was taken (the screen then shows the next card in a new one, never this one coming back
   * first), back to nothing once it was refused.
   */
  protected readonly offset = linkedSignal<boolean, number>({
    source: this.refused,
    computation: (refused, previous) => (!refused && previous ? previous.value : 0),
  });

  protected readonly transform = computed(() => {
    const offset = this.offset();
    const tilt = Math.max(-8, Math.min(8, offset / 25));
    return `translateX(${offset}px) rotate(${tilt}deg)`;
  });
  /** How much each stamp shows: none at rest, all of it once letting go would answer. */
  protected readonly finishedShown = computed(() => clamp(this.offset() / SWIPE));
  protected readonly notFinishedShown = computed(() => clamp(-this.offset() / SWIPE));
  protected readonly leaning = computed(() => swiped(this.offset()));

  protected readonly hue = computed(() => coverHue(this.game().game_id));
  protected readonly cover = computed(() =>
    coverAddress(this.game().game_id, this.game().cover_source),
  );

  /** The last session, as it reads inside a sentence: "yesterday", "3 days ago". */
  protected readonly last = computed(() => {
    const moment = this.game().last_played_at;
    if (!moment) return null;
    const ago = formatAgo(moment, this.now(), this.language());
    return {
      ago: ago.charAt(0).toLocaleLowerCase(this.language()) + ago.slice(1),
      moment: formatMoment(moment, this.language()),
    };
  });

  protected readonly played = computed(() =>
    saidPlaytime(this.game().playtime_seconds ?? 0, this.language()),
  );
  protected readonly normally = computed(() => {
    const seconds = this.game().normally_seconds;
    return seconds ? saidPlaytime(seconds, this.language()) : null;
  });
  protected readonly scale = computed(() =>
    timeScale(this.game().playtime_seconds, this.game().normally_seconds),
  );

  protected grab(event: PointerEvent): void {
    // A second finger on the card does not drag it.
    if (this.busy() || event.isPrimary === false) return;
    if (this.start() !== null) return;
    (event.currentTarget as HTMLElement).setPointerCapture?.(event.pointerId);
    this.start.set({ pointer: event.pointerId, x: event.clientX });
  }

  protected drag(event: PointerEvent): void {
    const start = this.start();
    if (start?.pointer === event.pointerId) this.offset.set(event.clientX - start.x);
  }

  /** A drag the browser took over (a gesture of the system): nothing is answered, the card comes back. */
  protected cancel(event: PointerEvent): void {
    if (this.start()?.pointer !== event.pointerId) return;
    this.start.set(null);
    this.offset.set(0);
  }

  protected release(event: PointerEvent): void {
    if (this.start()?.pointer !== event.pointerId) return;
    this.start.set(null);
    const answer = swiped(this.offset());
    if (answer) this.answered.emit(answer);
    else this.offset.set(0);
  }
}

function clamp(value: number): number {
  return Math.max(0, Math.min(1, value));
}

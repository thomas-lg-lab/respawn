import { Component, computed, input, output, signal } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { type LibraryGame, coverAddress } from '@respawn/data';
import { Cover } from '@respawn/ui';
import { formatAgo, formatMoment, saidPlaytime } from '@app/format/format';
import { coverHue } from '@app/games/game-list';
import { type DeckAnswer, SWIPE, swiped, timeScale } from '../deck';

/**
 * One game that may be finished, as a card: its cover and title, its last session, and its time
 * against the length IGDB's players give it, on one scale. Dragged right it says "finished",
 * left "not finished", up "no end", once far enough ({@link SWIPE}); let go short of it, it comes back. Once
 * answered it stays where it was let go, the screen taking it away from there and putting the
 * next card in a new one. One pointer drags it: a second finger neither moves nor lets it go.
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
  readonly answered = output<DeckAnswer>();
  /**
   * How far the card leans towards an answer, from 0 at rest to 1 once letting go would answer:
   * the next card comes forward with it. Back to 0 when the card comes back unanswered.
   */
  readonly leaned = output<number>();

  /** The pointer that drags the card, and where it started, while a drag is going on. */
  private readonly start = signal<{ pointer: number; x: number; y: number } | null>(null);
  protected readonly dragging = computed(() => this.start() !== null);
  /** How far the card is dragged, in pixels: kept once let go on an answer, the card leaving from there. */
  protected readonly offset = signal({ x: 0, y: 0 });

  protected readonly transform = computed(() => {
    const { x, y } = this.offset();
    const tilt = Math.max(-8, Math.min(8, x / 25));
    return `translate(${x}px, ${y}px) rotate(${tilt}deg)`;
  });
  /** Whether the card goes more up than across: "no end" is the stamp shown, alone. */
  private readonly upwards = computed(() => -this.offset().y > Math.abs(this.offset().x));
  /** How much each stamp shows: none at rest, all of it once letting go would answer. */
  protected readonly finishedShown = computed(() =>
    this.upwards() ? 0 : clamp(this.offset().x / SWIPE),
  );
  protected readonly notFinishedShown = computed(() =>
    this.upwards() ? 0 : clamp(-this.offset().x / SWIPE),
  );
  protected readonly endlessShown = computed(() =>
    this.upwards() ? clamp(-this.offset().y / SWIPE) : 0,
  );
  protected readonly leaning = computed(() => swiped(this.offset().x, this.offset().y));
  /** How big each stamp is: it grows as the card leans, and pops once letting go would answer. */
  protected readonly finishedScale = computed(() => stampScale(this.finishedShown()));
  protected readonly notFinishedScale = computed(() => stampScale(this.notFinishedShown()));
  protected readonly endlessScale = computed(() => stampScale(this.endlessShown()));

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
    // A second finger on the card does not drag it, nor a mouse's other buttons: a right click's
    // menu may keep its release from the page, and the card would follow a mouse no longer held.
    if (event.isPrimary === false || event.button !== 0) return;
    if (this.start() !== null) return;
    (event.currentTarget as HTMLElement).setPointerCapture?.(event.pointerId);
    this.start.set({ pointer: event.pointerId, x: event.clientX, y: event.clientY });
  }

  protected drag(event: PointerEvent): void {
    const start = this.start();
    if (start?.pointer !== event.pointerId) return;
    // Nothing held any more, its release lost on the way: the card comes back, answering nothing.
    if (event.buttons === 0) {
      this.cancel(event);
      return;
    }
    // Down answers nothing: the card follows it only a little.
    const y = event.clientY - start.y;
    const x = event.clientX - start.x;
    this.offset.set({ x, y: y > 0 ? y / 4 : y });
    this.leaned.emit(clamp(Math.max(Math.abs(x), -y) / SWIPE));
  }

  /**
   * A drag the browser took over (a gesture of the system), or whose pointer the card lost before
   * its release: nothing is answered, the card comes back. A release loses the pointer too, after
   * it: the drag is over by then, and nothing moves.
   */
  protected cancel(event: PointerEvent): void {
    if (this.start()?.pointer !== event.pointerId) return;
    this.start.set(null);
    this.offset.set({ x: 0, y: 0 });
    this.leaned.emit(0);
  }

  protected release(event: PointerEvent): void {
    if (this.start()?.pointer !== event.pointerId) return;
    this.start.set(null);
    const answer = swiped(this.offset().x, this.offset().y);
    if (answer) {
      this.answered.emit(answer);
      return;
    }
    this.offset.set({ x: 0, y: 0 });
    this.leaned.emit(0);
  }
}

function stampScale(shown: number): number {
  return shown >= 1 ? 1.08 : 0.7 + 0.3 * shown;
}

function clamp(value: number): number {
  return Math.max(0, Math.min(1, value));
}

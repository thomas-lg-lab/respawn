import type { GameStatus, LibraryGame } from '@respawn/data';

/**
 * The three answers the deck takes for a game that may be finished: finished (its status, set by
 * hand), not finished (kept with the time played, until it is played half as long again), and no
 * end to reach (the mark, which keeps it off the deck for good).
 */
export const ANSWERS = ['not_finished', 'endless', 'finished'] as const;
export type DeckAnswer = (typeof ANSWERS)[number];

/**
 * A game answered on this visit, and its answer: the last one can be taken back. The game is as
 * the deck read it when it opened, what was said of it before the answer with it.
 */
export interface Given {
  readonly game: LibraryGame;
  readonly answer: DeckAnswer;
}

/** How far a card is dragged, in pixels, before letting it go answers. */
export const SWIPE = 120;

/**
 * What a card dragged that far says, across (`x`) and up (`y`, negative upwards): right is
 * finished, left is not finished, up is no end, once {@link SWIPE} away; up wins only when the
 * card went more up than across. Short of it every way, nothing yet.
 */
export function swiped(x: number, y = 0): DeckAnswer | null {
  if (-y >= SWIPE && -y > Math.abs(x)) return 'endless';
  if (x >= SWIPE) return 'finished';
  if (x <= -SWIPE) return 'not_finished';
  return null;
}

/**
 * The status a game had by hand before it was answered finished, with its date, which taking the
 * answer back sets again as it was: a game on the deck is never finished or dropped by hand, but
 * may be to play, playing or paused. Null when its sessions said it, or nothing did: the status
 * is then taken away.
 */
export function statusBefore(game: LibraryGame): GameStatus | null {
  return game.status?.set_by === 'hand' ? game.status : null;
}

/** How many games of the visit got each answer, the ones none got left out, in the deck's order. */
export function tally(given: readonly Given[]): { answer: DeckAnswer; count: number }[] {
  return ANSWERS.map((answer) => ({
    answer,
    count: given.filter((each) => each.answer === answer).length,
  })).filter((each) => each.count > 0);
}

/**
 * The time played and the usual length on one scale, each in percent of its end: the longer of
 * the two and a little more, so neither touches the end. Null without a length to set it against.
 */
export function timeScale(
  played: number | null,
  normally: number | null,
): { played: number; normally: number } | null {
  if (!played || played <= 0 || !normally || normally <= 0) return null;
  const end = Math.max(played, normally) * 1.15;
  return { played: (100 * played) / end, normally: (100 * normally) / end };
}

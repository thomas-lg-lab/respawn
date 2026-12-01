import type { DeckAnswer } from './deck';

/** How long a card takes to leave or to come, in milliseconds: short, a deck is answered in a row. */
export const MOTION_MS = 160;
/** How far a card slides as it leaves, or as it comes back, in pixels. */
const SLIDE = 48;

/** The side an answer sends a card to: right finished, left not finished; "no end" lifts it. */
function away(answer: DeckAnswer): Keyframe {
  switch (answer) {
    case 'finished':
      return { transform: `translateX(${SLIDE}px) rotate(4deg)`, opacity: 0 };
    case 'not_finished':
      return { transform: `translateX(${-SLIDE}px) rotate(-4deg)`, opacity: 0 };
    case 'endless':
      return { transform: `translateY(${-SLIDE / 3}px)`, opacity: 0 };
  }
}

const REST: Keyframe = { transform: 'none', opacity: 1 };

/**
 * Plays a card's motion, then says it is done: at once where nothing moves, a browser without the
 * Web Animations API or a reader who asked for less motion.
 */
function play(target: Element, frames: Keyframe[], easing: string, done: () => void): void {
  const still =
    typeof target.animate !== 'function' ||
    globalThis.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
  if (still) {
    done();
    return;
  }
  const animation = target.animate(frames, { duration: MOTION_MS, easing });
  animation.finished.then(done, done);
}

/**
 * A card leaving: a little further on the side of its answer, from where it was let go, as it
 * fades; with no answer (another card took its place), it fades where it is. Out of reach of the
 * hand and of a screen reader while it goes.
 */
export function cardLeaves(target: Element, answer: DeckAnswer | null, done: () => void): void {
  target.setAttribute('inert', '');
  play(target, [REST, answer ? away(answer) : { opacity: 0 }], 'ease-in', done);
}

/**
 * A card coming: from the side it left by when it comes back (an answer taken back or refused),
 * from nowhere otherwise, fading in over the deck.
 */
export function cardArrives(target: Element, back: DeckAnswer | null, done: () => void): void {
  play(target, [back ? away(back) : { opacity: 0 }, REST], 'cubic-bezier(.2,.8,.3,1)', done);
}

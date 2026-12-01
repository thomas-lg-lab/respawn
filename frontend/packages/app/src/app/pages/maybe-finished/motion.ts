import type { DeckAnswer } from './deck';

/** How long a card takes to leave or to come, in milliseconds: short, a deck is answered in a row. */
export const MOTION_MS = 160;
/**
 * How long a card answered without being dragged takes to leave (a button, a key): long enough to
 * see its stamp, which a swipe showed already.
 */
const SENT_MS = 420;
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
 * How the next card shows under the one answered: a little smaller and lower at rest, its edge only
 * in view, what it says faint over the deck; as the card above leans (`lean`, 0 to 1), it comes
 * forward, as it is once letting go would answer.
 */
export function under(lean: number): { transform: string; opacity: number } {
  const rest = 1 - lean;
  return {
    transform: `translateY(${24 * rest}px) scale(${1 - 0.06 * rest})`,
    opacity: 1 - 0.65 * rest,
  };
}

/**
 * A card sent by a button or a key: it moves off a little with its stamp on, holds it a moment in
 * view, then goes on further than a swiped one as it fades.
 */
function sent(answer: DeckAnswer): Keyframe[] {
  const side = answer === 'finished' ? 1 : answer === 'not_finished' ? -1 : 0;
  const at = (x: number, tilt: number, lift: number) =>
    side ? `translateX(${side * x}px) rotate(${side * tilt}deg)` : `translateY(${-lift}px)`;
  return [
    { ...REST, easing: 'cubic-bezier(.2,.8,.3,1)' },
    { transform: at(18, 3, 6), opacity: 1, offset: 0.45, easing: 'ease-in' },
    { transform: at(2 * SLIDE + 24, 8, SLIDE / 2), opacity: 0 },
  ];
}

/** Whether nothing moves: a browser without the Web Animations API, or a reader who asked for less motion. */
function still(target: Element): boolean {
  return (
    typeof target.animate !== 'function' ||
    (globalThis.matchMedia?.('(prefers-reduced-motion: reduce)').matches ?? false)
  );
}

/**
 * Plays a card's motion, then says it is done: at once where nothing moves, a browser without the
 * Web Animations API or a reader who asked for less motion.
 */
function play(
  target: Element,
  frames: Keyframe[],
  easing: string,
  done: () => void,
  duration = MOTION_MS,
): void {
  if (still(target)) {
    done();
    return;
  }
  const animation = target.animate(frames, { duration, easing });
  animation.finished.then(done, done);
}

/**
 * A card leaving: swiped, a little further on the side of its answer, from where it was let go, as
 * it fades; sent by a button or a key, slower, its stamp held a moment in view; with no answer
 * (another card took its place), it fades where it is. Over the next card, out of reach of the hand
 * and of a screen reader while it goes.
 */
export function cardLeaves(target: Element, answer: DeckAnswer | null, done: () => void): void {
  target.setAttribute('inert', '');
  target.classList.add('z-10');
  // A card let go past the point of answering leans; one sent by a button or a key does not.
  const swiped = target.querySelector('[data-deck-card][data-leaning]') !== null;
  // Its answer's stamp shows as it goes, whether a swipe or a button said it.
  const stamp = answer && target.querySelector(`[data-stamp="${answer}"]`);
  if (stamp && typeof stamp.animate === 'function') {
    // Pressed on like a stamp: a little big, then its size; shown at once for less motion.
    const pressed = !still(stamp);
    stamp.animate(
      [
        { opacity: 1, scale: pressed ? 1.3 : 1 },
        { opacity: 1, scale: 1 },
      ],
      {
        duration: pressed ? MOTION_MS * 0.75 : 0,
        easing: 'cubic-bezier(.34,1.56,.64,1)',
        fill: 'forwards',
      },
    );
  }
  if (answer && !swiped) {
    play(target, sent(answer), 'linear', done, SENT_MS);
    return;
  }
  play(target, [REST, answer ? away(answer) : { opacity: 0 }], 'ease-in', done);
}

/**
 * A card coming: from the side it left by when it comes back (an answer taken back or refused);
 * otherwise from under the deck, where it was as the next card (`lean`, how far it had come
 * forward), to its place.
 */
export function cardArrives(
  target: Element,
  back: DeckAnswer | null,
  lean: number,
  done: () => void,
): void {
  const from = back ? away(back) : { ...under(lean), opacity: 1 };
  play(target, [from, REST], 'cubic-bezier(.2,.8,.3,1)', done, back ? MOTION_MS : SENT_MS / 2);
}

/** The next card coming under the deck once the one above it moved up: it fades in there. */
export function cardComesUnder(target: Element, done: () => void): void {
  play(target, [{ opacity: 0 }, { opacity: 1 }], 'ease-out', done);
}

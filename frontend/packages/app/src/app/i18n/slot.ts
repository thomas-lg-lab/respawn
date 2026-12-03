/**
 * Where an element goes in a sentence (a link, a figure drawn larger): the translation takes it as
 * a placeholder's value, and the template writes the words on each side of it, so each language
 * puts the element where its own sentence needs it. A character of Unicode's private use area:
 * no translation holds one.
 */
export const SLOT = '';

/** The words of a sentence before and after the slot it was given; all before for none. */
export interface AroundSlot {
  readonly before: string;
  readonly after: string;
}

export function aroundSlot(sentence: string): AroundSlot {
  const at = sentence.indexOf(SLOT);
  return at < 0
    ? { before: sentence, after: '' }
    : { before: sentence.slice(0, at), after: sentence.slice(at + SLOT.length) };
}

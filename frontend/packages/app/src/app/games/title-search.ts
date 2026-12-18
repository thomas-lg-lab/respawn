import type { LibraryGame } from '@respawn/data';
import { sorted } from './game-list';

/**
 * What a search of the titles finds among the games the browser holds, how close each one is,
 * and where in its title: the header's suggestions and the Library's search read it alike.
 */

/** Lower case and without accents, so "pokemon" finds "Pokémon". */
export function plain(text: string): string {
  return text
    .normalize('NFD')
    .replace(/\p{Diacritic}/gu, '')
    .toLowerCase();
}

/**
 * Each game's title as a search reads it, made once per game the library gave: a keystroke
 * reads every title, and a new reading of the library gives new games.
 */
const plainTitles = new WeakMap<LibraryGame, string>();

function plainTitle(game: LibraryGame): string {
  let title = plainTitles.get(game);
  if (title === undefined) {
    title = plain(game.name ?? '');
    plainTitles.set(game, title);
  }
  return title;
}

/**
 * The games whose title holds what was typed; all of them when nothing was. A game no source
 * has named yet has no title to find.
 */
export function matching(games: readonly LibraryGame[], typed: string): LibraryGame[] {
  const needle = plain(typed.trim());
  return needle ? games.filter((game) => plainTitle(game).includes(needle)) : [...games];
}

/** A letter or a figure: what a word is made of. */
const IN_WORD = /[\p{L}\p{N}]/u;
/** A mark that goes with the letter before it, when an accent is written apart. */
const MARK = /\p{M}/u;

/**
 * How many letters a search is made of, as `matching` reads it: without the case, the accents
 * and the signs it ignores. None means the search asks for nothing.
 */
export function letters(typed: string): number {
  return [...plain(typed.trim())].length;
}

/** Whether a title holds what was typed at the start of one of its words. */
function startsWord(title: string, needle: string): boolean {
  for (let at = title.indexOf(needle); at !== -1; at = title.indexOf(needle, at + 1)) {
    if (at === 0 || !IN_WORD.test(title.charAt(at - 1))) return true;
  }
  return false;
}

/**
 * The games a search suggests for what was typed, the closest first: a title that starts with
 * it, then one a word of which does, then any that holds it; among those as close, the most
 * played first. "he" is more likely the start of a title than the end of "The". None when the
 * search asks for nothing: only signs that `matching` ignores.
 */
export function suggested(
  games: readonly LibraryGame[],
  typed: string,
  language: string,
): LibraryGame[] {
  const needle = plain(typed.trim());
  if (!needle) return [];

  const distances = new Map(
    matching(games, typed).map((game) => {
      const title = plainTitle(game);
      return [game, title.startsWith(needle) ? 0 : startsWord(title, needle) ? 1 : 2] as const;
    }),
  );
  // The sort keeps the order of what it cannot tell apart: the playtime's, then the title's.
  return sorted([...distances.keys()], 'playtime', language).sort(
    (a, b) => distances.get(a)! - distances.get(b)!,
  );
}

/** A title cut around what was typed, to show where it was found. */
export interface FoundTitle {
  readonly before: string;
  readonly found: string;
  readonly after: string;
}

/**
 * Where a title holds what was typed, found the way `matching` finds it: whatever the case
 * and the accents. At the start of a word when it is there, since that is what ranked the
 * title first; else where it first is. `null` when the title does not hold it, or when nothing
 * was typed.
 */
export function foundIn(title: string, typed: string): FoundTitle | null {
  const needle = plain(typed.trim());
  if (!needle) return null;

  let first: FoundTitle | null = null;
  for (let start = 0; start < title.length; start++) {
    // A find never starts on what the search ignores: an accent written apart, a sign.
    if (!plain(title.charAt(start)) || !plain(title.slice(start)).startsWith(needle)) continue;

    let end = start + 1;
    while (plain(title.slice(start, end)).length < needle.length) end++;
    // An accent written apart stays with its letter.
    while (end < title.length && MARK.test(title.charAt(end))) end++;

    const found = {
      before: title.slice(0, start),
      found: title.slice(start, end),
      after: title.slice(end),
    };
    if (start === 0 || !IN_WORD.test(title.charAt(start - 1))) return found;
    first ??= found;
  }
  return first;
}

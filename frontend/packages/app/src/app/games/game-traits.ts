import type { LibraryGame } from '@respawn/data';

/**
 * What is said of one game wherever it is shown: whether a store still lists it, where its
 * stores and the game database have it, and its placeholder cover's hue and initial.
 */

/** No store lists the game any more: every copy of it is flagged. */
export function isMissing(game: Pick<LibraryGame, 'entries'>): boolean {
  return game.entries.length > 0 && game.entries.every((entry) => entry.missing_since !== null);
}

/**
 * A game's page on IGDB, as the API gives it, or none: an address that does not lead to IGDB's
 * own site is never followed.
 */
export function igdbPage(url: string | null | undefined): string | null {
  return url?.startsWith('https://www.igdb.com/games/') ? url : null;
}

/**
 * The address that asks the Steam client of this machine to launch the game: `steam://run/`
 * and the game's number at Steam. `null` when no copy of it is still listed there, or when
 * what the store gave as its number is not one: nothing else ever goes into that address.
 */
export function steamLaunchAddress(game: Pick<LibraryGame, 'entries'>): string | null {
  const owned = game.entries.find(
    (entry) =>
      entry.source === 'steam' && entry.missing_since === null && /^\d+$/.test(entry.external_id),
  );
  return owned ? `steam://run/${owned.external_id}` : null;
}

/**
 * The game's page on the Steam store, from any copy of it Steam knows, listed or not. `null`
 * when Steam knows none, or when what it gave as the game's number is not one.
 */
export function steamStoreAddress(stores: readonly { source: string; external_id: string }[]) {
  const known = steamCopy(stores);
  return known ? `https://store.steampowered.com/app/${known.external_id}/` : null;
}

/**
 * What the players on Linux say of the game: its page on ProtonDB, which goes by its number at
 * Steam. `null` as for `steamStoreAddress`.
 */
export function protonDbAddress(stores: readonly { source: string; external_id: string }[]) {
  const known = steamCopy(stores);
  return known ? `https://www.protondb.com/app/${known.external_id}` : null;
}

function steamCopy<T extends { source: string; external_id: string }>(
  stores: readonly T[],
): T | undefined {
  return stores.find((store) => store.source === 'steam' && /^\d+$/.test(store.external_id));
}

/**
 * The first character of a title, whole (an emoji is one, though it is two in a string), in
 * capitals; empty for a game no source has named.
 */
export function titleInitial(name: string | null, language: string): string {
  return ([...(name ?? '').trim()][0] ?? '').toLocaleUpperCase(language);
}

/**
 * The hue of a game's placeholder cover, 0 to 359: always the same for one game, and spread
 * over the wheel from one game to the next.
 */
export function coverHue(gameId: string): number {
  let hash = 0;
  for (const letter of gameId) hash = (hash * 31 + letter.charCodeAt(0)) >>> 0;
  return hash % 360;
}

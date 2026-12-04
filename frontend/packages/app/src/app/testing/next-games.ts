import type { LibraryGame, NextGame, NextGames, ReasonFeature, StoreTag } from '@respawn/data';
import { game } from './games';

const HOUR = 3600;

/**
 * A game proposed to play next, as the API gives one: never launched, 12 hours long, close to
 * Hades (174 h) and Celeste (61 h), a Souls-like tag weighing most, unless `values` say otherwise.
 */
export function proposal(
  name: string,
  {
    kind = 'never',
    score = 0.8421,
    features = [
      { kind: 'store_tag', key: 'steam:29482', share: 0.5 },
      { kind: 'genre', key: 'Platform', share: 0.3 },
      { kind: 'theme', key: 'Fantasy', share: 0.1 },
    ],
    like = [
      {
        game_id: '00000000-0000-4000-9000-000000000101',
        name: 'Hades',
        playtime_seconds: 174 * HOUR,
      },
      {
        game_id: '00000000-0000-4000-9000-000000000102',
        name: 'Celeste',
        playtime_seconds: 61 * HOUR,
      },
    ],
    values = {},
  }: {
    kind?: NextGame['kind'];
    score?: number;
    features?: ReasonFeature[];
    like?: NextGame['reason']['like'];
    values?: Partial<LibraryGame>;
  } = {},
): NextGame {
  return {
    game: game(name, { normally_seconds: 12 * HOUR, ...values }),
    kind,
    score,
    reason: { features, like },
  };
}

/** The first proposals as the API answers them: these, out of `total`, with none set aside. */
export function proposals(
  games: NextGame[],
  { total = games.length, limit = 10, setAside = 0 } = {},
): NextGames {
  return { total, offset: 0, limit, set_aside: setAside, games };
}

/** The names of the tag the proposals bear, as `/store-tags` gives them. */
export const PROPOSAL_TAGS: StoreTag[] = [
  { key: 'steam:29482', names: { en: 'Souls-like', fr: 'De type Souls' } },
];

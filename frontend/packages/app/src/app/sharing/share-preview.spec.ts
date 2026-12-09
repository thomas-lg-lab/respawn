import type { LibraryGame } from '@respawn/data';
import { previewGame } from './share-preview';

function game(id: string, parts: Partial<LibraryGame> = {}): LibraryGame {
  return {
    game_id: id,
    name: id,
    playtime_seconds: null,
    recent_playtime_seconds: null,
    last_played_at: null,
    entries: [],
    cover_source: null,
    genres: [],
    themes: [],
    normally_seconds: null,
    store_tags: [],
    status: null,
    endless_since: null,
    not_finished: null,
    favourite_since: null,
    ...parts,
  };
}

describe('previewGame', () => {
  it('has nothing to show of an empty library', () => {
    expect(previewGame([])).toBeNull();
  });

  it('picks the game that shows the most, then the one played last', () => {
    const played = game('played', {
      last_played_at: '2026-12-08T20:00:00Z',
      playtime_seconds: 7200,
    });
    const later = game('later', { last_played_at: '2026-12-09T20:00:00Z' });
    const loved = game('loved', {
      favourite_since: '2026-11-01T00:00:00Z',
      last_played_at: '2026-10-01T00:00:00Z',
      status: { value: 'finished', set_by: 'hand', since: '2026-10-02T00:00:00Z' },
    });

    expect(previewGame([played, later])?.id).toBe('later');
    const picked = previewGame([played, loved, later])!;
    expect(picked.id).toBe('loved');
    expect(picked.favourite).toBe(true);
    expect(picked.statusByHand).toBe('finished');
    expect(picked.statusFromPlay).toBeNull();
  });

  it('keeps a status followed from play apart from one set by hand, and no time for a game never launched', () => {
    const playing = previewGame([
      game('playing', {
        last_played_at: '2026-12-09T20:00:00Z',
        status: { value: 'playing', set_by: 'play', since: '2026-12-01T00:00:00Z' },
        playtime_seconds: 0,
      }),
    ])!;

    expect(playing.statusFromPlay).toBe('playing');
    expect(playing.statusByHand).toBeNull();
    expect(playing.playtime).toBeNull();
  });
});

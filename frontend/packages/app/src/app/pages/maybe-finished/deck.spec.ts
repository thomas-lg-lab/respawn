import { game } from '@app/testing/games';
import { SWIPE, statusBefore, swiped, tally, timeScale } from './deck';

describe('the deck of maybe finished', () => {
  it('answers a card let go far enough: right finished, left not finished', () => {
    expect(swiped(SWIPE)).toBe('finished');
    expect(swiped(-SWIPE - 40)).toBe('not_finished');
    expect(swiped(SWIPE - 1)).toBeNull();
    expect(swiped(-SWIPE + 1)).toBeNull();
    expect(swiped(0)).toBeNull();
  });

  it('gives back the status a game had by hand with its date, and none for one its sessions said', () => {
    const since = '2026-11-30T10:00:00Z';
    expect(
      statusBefore(game('A', { status: { value: 'to_play', set_by: 'hand', since } })),
    ).toEqual({ value: 'to_play', set_by: 'hand', since });
    expect(statusBefore(game('B', { status: { value: 'paused', set_by: 'play', since } }))).toBe(
      null,
    );
    expect(statusBefore(game('C'))).toBeNull();
  });

  it('counts the answers in the order of the buttons, leaving out those none got', () => {
    const [a, b, c] = [game('A'), game('B'), game('C')];
    expect(
      tally([
        { game: a, answer: 'finished' },
        { game: b, answer: 'not_finished' },
        { game: c, answer: 'finished' },
      ]),
    ).toEqual([
      { answer: 'not_finished', count: 1 },
      { answer: 'finished', count: 2 },
    ]);
    expect(tally([])).toEqual([]);
  });

  it('sets the time and the usual length on one scale, neither at its end', () => {
    const scale = timeScale(46 * 3600, 23 * 3600)!;
    expect(scale.played).toBeCloseTo(100 / 1.15);
    expect(scale.normally).toBeCloseTo(50 / 1.15);
    expect(timeScale(3600, null)).toBeNull();
    expect(timeScale(0, 3600)).toBeNull();
  });
});

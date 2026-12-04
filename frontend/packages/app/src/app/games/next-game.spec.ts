import { proposal } from '@app/testing/next-games';
import { arcadeScore, proposalView, timeChoice, timeFilter } from './next-game';

describe('next game', () => {
  it('writes a score in six digits, and one under zero as none', () => {
    expect(arcadeScore(0.8421)).toBe('000842');
    expect(arcadeScore(1234.5678)).toBe('1234568');
    expect(arcadeScore(-0.2)).toBe('000000');
  });

  it('reads the time chip from the address, every length for a word it does not know', () => {
    expect(timeChoice('weeks')).toBe('weeks');
    expect(timeChoice('all')).toBe('all');
    expect(timeChoice('forever')).toBe('all');
    expect(timeChoice(null)).toBe('all');
    expect(timeFilter(timeChoice('weeks'))).toEqual({ lengths: ['medium', 'long'] });
    expect(timeFilter(timeChoice('resume'))).toEqual({ kinds: ['paused'] });
  });

  it('measures each feature against the strongest, and names a tag in the language shown', () => {
    const names = new Map([['steam:29482', { en: 'Souls-like', fr: 'De type Souls' }]]);
    const view = proposalView(proposal('Hollow Knight'), names, 'fr');

    expect(view.features.map((each) => [each.name, each.max, each.heard])).toEqual([
      // The French percent sign follows a no-break space.
      ['De type Souls', 0.5, '100\u00a0%'],
      ['Platform', 0.5, '60\u00a0%'],
      ['Fantasy', 0.5, '20\u00a0%'],
    ]);
    expect(view.meta.key).toBe('next.meta.never');
  });

  it('says a length unknown, and keeps two games played at most', () => {
    const next = proposal('Inside', {
      values: { normally_seconds: null },
      like: [
        { game_id: 'a', name: 'Hades', playtime_seconds: null },
        { game_id: 'b', name: 'Celeste', playtime_seconds: 3600 },
        { game_id: 'c', name: 'Tunic', playtime_seconds: 7200 },
      ],
    });
    const view = proposalView(next, new Map(), 'en');

    expect(view.meta).toEqual({ key: 'next.meta.neverAlone', length: null, played: null });
    expect(view.like.map((each) => [each.name, each.time])).toEqual([
      ['Hades', null],
      ['Celeste', { key: 'duration.hours', count: '1' }],
    ]);
  });
});

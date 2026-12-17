import { TestBed } from '@angular/core/testing';
import type { GameStanding, LibraryGame } from '@respawn/data';
import { TEST_LINKED_ACCOUNT } from '@respawn/data/testing';
import type { Language } from '@app/i18n/language';
import { ACCOUNT, api, button, start, text } from '@app/testing/app-testing';
import { ago, game } from '@app/testing/games';
import { told } from '@app/testing/linked-accounts';
import '../../layout/shell';
import './maybe-finished';

const LIST = '/library/maybe-finished';
const SINCE = '2026-12-01T10:00:00Z';
const HOUR = 3600;

/** What the API answers once an answer about a game was kept. */
function standing(values: Partial<GameStanding> = {}): GameStanding {
  return {
    status: null,
    endless_since: null,
    not_finished: null,
    favourite_since: null,
    ...values,
  };
}

/** Three games that may be finished, the last played first, as the API lists them. */
function offered(): LibraryGame[] {
  return [
    game('Hades', {
      playtime_seconds: 46 * HOUR,
      last_played_at: ago(4),
      normally_seconds: 23 * HOUR,
      status: { value: 'playing', set_by: 'play', since: ago(4) },
    }),
    game('Celeste', {
      playtime_seconds: 19 * HOUR,
      last_played_at: ago(40),
      normally_seconds: 12 * HOUR,
      status: { value: 'to_play', set_by: 'hand', since: SINCE },
    }),
    game('Factorio', {
      playtime_seconds: 300 * HOUR,
      last_played_at: ago(400),
      normally_seconds: 60 * HOUR,
    }),
  ];
}

describe('Maybe finished', () => {
  /** Opens the deck, signed in, the API listing these games, or refusing to for `null`. */
  async function open(games: LibraryGame[] | null, language: Language = 'fr') {
    const { harness, server, arrived } = await start('/maybe-finished', language);
    await server.answer('/me', ACCOUNT);
    await arrived;
    await server.answer('/linked-accounts', told([TEST_LINKED_ACCOUNT]));
    if (games) await server.answer(LIST, { games });
    else await server.refuse(LIST, 503, 'database_unavailable');
    await harness.fixture.whenStable();
    return { harness, server, screen: harness.fixture.nativeElement as HTMLElement };
  }

  const card = (screen: HTMLElement) => screen.querySelector<HTMLElement>('[data-deck-card]');
  const answer = (screen: HTMLElement, which: string) =>
    screen.querySelector<HTMLButtonElement>(`[data-answer="${which}"]`)!;

  /**
   * A pointer event of the card, by one pointer: the first one unless said, its main button
   * held from its press to its release unless said.
   */
  function pointer(
    screen: HTMLElement,
    type: string,
    clientX: number,
    id = 1,
    clientY = 300,
    { button = 0, buttons = type === 'pointerup' ? 0 : 1 }: MouseEventInit = {},
  ): void {
    const event = new MouseEvent(type, { clientX, clientY, button, buttons, bubbles: true });
    Object.defineProperties(event, { pointerId: { value: id }, isPrimary: { value: id === 1 } });
    card(screen)!.dispatchEvent(event);
  }

  /** Drags the card that far and lets it go, as a finger or a mouse does. */
  function drag(screen: HTMLElement, by: number): void {
    pointer(screen, 'pointerdown', 200);
    pointer(screen, 'pointermove', 200 + by);
    pointer(screen, 'pointerup', 200 + by);
  }

  beforeEach(() => localStorage.clear());
  afterEach(() => api().http.verify());

  it('shows the first game, its time against its usual length, under the home tab', async () => {
    const { screen } = await open(offered());

    expect(text(screen, 'h1')).toBe('Peut-être finis');
    expect(text(screen, '[data-position]')).toBe('1 sur 3');
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Hades');
    expect(text(screen, '[data-last]')).toBe('Dernière session il y a 4 jours');
    expect(text(screen, '[data-played] .type-figure')).toBe('46 h');
    expect(text(screen, '[data-played] .text-muted')).toBe('de jeu');
    expect(text(screen, '[data-normally]')).toBe('normalement 23 h');
    expect(screen.querySelector('[data-scale]')).not.toBeNull();
    expect(text(screen, '[data-back]')).toBe('Accueil');
    // The deck stands under the home: its tab says so, in the row and in the phone's bar,
    // without being the page.
    const current = [...screen.querySelectorAll('[data-tabs] a[aria-current]')].map((tab) => [
      tab.textContent.trim(),
      tab.getAttribute('aria-current'),
    ]);
    expect(current).toEqual([
      ['Accueil', 'true'],
      ['Accueil', 'true'],
    ]);
  });

  it('says the last answer alone, and gives the focus to the end of the deck once the buttons go', async () => {
    const [hades, celeste] = offered();
    const { harness, server, screen } = await open([hades!, celeste!]);
    // The region is there, and silent, before the first answer: that one is heard too.
    expect(text(screen, '[data-last-said][role="status"]')).toBe('');

    answer(screen, 'finished').click();
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
    // The sentence is the live region, not the buttons beside it.
    expect(text(screen, '[data-last-said][role="status"]')).toBe('Hades : fini.');
    expect(screen.querySelector('[data-last-answer] [role="status"]')).toBeNull();

    const last = answer(screen, 'not_finished');
    last.focus();
    last.click();
    (await server.request(`/games/${celeste!.game_id}/not-finished`)).flush(
      standing({ not_finished: { playtime_seconds: 19 * HOUR, at: SINCE } }),
    );
    await harness.fixture.whenStable();

    expect(screen.querySelector('[data-answers]')).toBeNull();
    expect(document.activeElement).toBe(screen.querySelector('[data-deck-done] h2'));
  });

  it('answers each game with a button, then counts what was said', async () => {
    const [hades, celeste, factorio] = offered();
    const { harness, server, screen } = await open([hades!, celeste!, factorio!]);

    answer(screen, 'finished').click();
    const finished = await server.request(`/games/${hades!.game_id}/status`);
    expect(finished.request.method).toBe('PUT');
    expect(finished.request.body).toEqual({ status: 'finished' });
    finished.flush(standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }));
    await harness.fixture.whenStable();
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Celeste');
    expect(text(screen, '[data-position]')).toBe('2 sur 3');
    expect(text(screen, '[data-last-answer] span')).toBe('Hades : fini.');

    answer(screen, 'not_finished').click();
    const notFinished = await server.request(`/games/${celeste!.game_id}/not-finished`);
    expect(notFinished.request.method).toBe('PUT');
    notFinished.flush(standing({ not_finished: { playtime_seconds: 19 * HOUR, at: SINCE } }));
    await harness.fixture.whenStable();
    expect(text(screen, '[data-last-answer] span')).toBe(
      'Celeste : pas fini. Il reviendra si vous y jouez encore une bonne part de son temps.',
    );

    answer(screen, 'endless').click();
    const endless = await server.request(`/games/${factorio!.game_id}/endless`);
    expect(endless.request.method).toBe('PUT');
    endless.flush(standing({ endless_since: SINCE }));
    await harness.fixture.whenStable();

    expect(card(screen)).toBeNull();
    expect(screen.querySelector('[data-answers]')).toBeNull();
    expect(text(screen, '[data-deck-done] h2')).toBe('Plus rien à confirmer');
    expect(
      [...screen.querySelectorAll('[data-tally] li')].map((each) => each.textContent.trim()),
    ).toEqual(['1 pas encore', '1 sans fin', '1 jeu fini']);
    // The list is not asked again under the hand that answers it.
    server.http.expectNone(`/api/v1${LIST}`);
  });

  it('answers with a swipe: right finished, left not finished, short of it nothing', async () => {
    const [hades, celeste] = offered();
    const { harness, server, screen } = await open([hades!, celeste!]);

    drag(screen, 60);
    await harness.fixture.whenStable();
    server.http.expectNone(() => true);
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Hades');

    drag(screen, 200);
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Celeste');

    drag(screen, -200);
    const notFinished = await server.request(`/games/${celeste!.game_id}/not-finished`);
    expect(notFinished.request.method).toBe('PUT');
    notFinished.flush(standing({ not_finished: { playtime_seconds: 19 * HOUR, at: SINCE } }));
    await harness.fixture.whenStable();
    expect(text(screen, '[data-deck-done] h2')).toBe('Plus rien à confirmer');
  });

  it('shows the next card under the one to answer, out of reach, and none under the last', async () => {
    const [hades, celeste] = offered();
    const { harness, server, screen } = await open([hades!, celeste!]);

    const next = () => screen.querySelector<HTMLElement>('[data-next-card]');
    expect(next()!.hasAttribute('inert')).toBe(true);
    expect(next()!.getAttribute('aria-hidden')).toBe('true');
    expect(text(next()!, '[data-name]')).toBe('Celeste');
    expect(text(next()!, '[data-position]')).toBe('2 sur 2');

    answer(screen, 'finished').click();
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Celeste');
    expect(next()).toBeNull();
  });

  it('answers no end with a swipe up, and nothing with one down', async () => {
    const [hades] = offered();
    const { harness, server, screen } = await open([hades!]);

    pointer(screen, 'pointerdown', 200);
    pointer(screen, 'pointermove', 210, 1, 600);
    pointer(screen, 'pointerup', 210, 1, 600);
    await harness.fixture.whenStable();
    server.http.expectNone(() => true);

    pointer(screen, 'pointerdown', 200);
    pointer(screen, 'pointermove', 220, 1, 300 - 200);
    await harness.fixture.whenStable();
    expect(card(screen)!.getAttribute('data-leaning')).toBe('endless');
    pointer(screen, 'pointerup', 220, 1, 300 - 200);
    const endless = await server.request(`/games/${hades!.game_id}/endless`);
    expect(endless.request.method).toBe('PUT');
    endless.flush(standing({ endless_since: SINCE }));
    await harness.fixture.whenStable();
    expect(text(screen, '[data-deck-done] h2')).toBe('Plus rien à confirmer');
  });

  it('lets one finger drag the card: a second neither moves it nor lets it go', async () => {
    const [hades] = offered();
    const { harness, server, screen } = await open([hades!]);

    pointer(screen, 'pointerdown', 200);
    pointer(screen, 'pointermove', 230);
    pointer(screen, 'pointerdown', 500, 2);
    pointer(screen, 'pointermove', 600, 2);
    pointer(screen, 'pointerup', 600, 2);
    await harness.fixture.whenStable();
    server.http.expectNone(() => true);
    expect(card(screen)!.getAttribute('data-leaning')).toBeNull();
    expect(card(screen)!.hasAttribute('data-dragging')).toBe(true);

    pointer(screen, 'pointerup', 230);
    await harness.fixture.whenStable();
    server.http.expectNone(() => true);
    expect(card(screen)!.hasAttribute('data-dragging')).toBe(false);
  });

  it('takes a card off at once, and puts one refused back on top', async () => {
    const [hades, celeste, factorio] = offered();
    const { harness, server, screen } = await open([hades!, celeste!, factorio!]);

    // The next card comes without waiting for the API, and the one after it too: while an answer
    // is on its way, nothing is stable, so the screen is drawn by hand.
    answer(screen, 'finished').click();
    TestBed.tick();
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Celeste');
    expect(text(screen, '[data-last-answer] span')).toBe('Hades : fini.');
    answer(screen, 'endless').click();
    TestBed.tick();
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Factorio');
    expect(text(screen, '[data-position]')).toBe('3 sur 3');

    await server.refuse(`/games/${hades!.game_id}/status`, 503, 'database_unavailable');
    // The refusal reaches the screen once the request's promise settled.
    await vi.waitFor(() => {
      TestBed.tick();
      expect(text(screen, '[data-refused]')).toBe(
        'Votre réponse n’a pas été enregistrée. Réessayez.',
      );
    });
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Hades');
    // Its own place in the deck, whatever was answered after it.
    expect(text(screen, '[data-position]')).toBe('1 sur 3');
    expect(text(screen, '[data-last-answer] span')).toBe(
      'Celeste : sans fin. Il ne reviendra pas ici.',
    );

    (await server.request(`/games/${celeste!.game_id}/endless`)).flush(
      standing({ endless_since: SINCE }),
    );
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-undo]')!.getAttribute('aria-disabled')).toBeNull();

    // Answered again, it leaves for the card that was shown before it came back.
    answer(screen, 'finished').click();
    TestBed.tick();
    expect(screen.querySelector('[data-refused]')).toBeNull();
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Factorio');
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
  });

  it('answers with the arrows and takes back with the system undo, never from a field', async () => {
    const [hades, celeste] = offered();
    const { harness, server, screen } = await open([hades!, celeste!]);
    const press = (key: string, init: KeyboardEventInit = {}, on: EventTarget = document) =>
      on.dispatchEvent(
        new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true, ...init }),
      );

    expect(text(screen, '[data-keys]')).toBe(
      'Au clavier : ← pas fini · ↑ sans fin depuis les boutons · → fini · Ctrl+Z annule.',
    );

    // Written in the search field, or with another key held, an arrow answers nothing.
    const field = document.createElement('input');
    document.body.append(field);
    press('ArrowRight', {}, field);
    field.remove();
    press('ArrowRight', { shiftKey: true });
    server.http.expectNone(() => true);

    // With nothing focused, a browser sends the key to the body.
    press('ArrowRight', {}, document.body);
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Celeste');

    // The undo button stands on the screen, outside the answers: up scrolls from it.
    const up = new KeyboardEvent('keydown', { key: 'ArrowUp', bubbles: true, cancelable: true });
    screen.querySelector('[data-undo]')!.dispatchEvent(up);
    expect(up.defaultPrevented).toBe(false);
    server.http.expectNone(() => true);

    press('z', { ctrlKey: true });
    const undone = await server.request(`/games/${hades!.game_id}/status`);
    expect(undone.request.method).toBe('DELETE');
    undone.flush(standing());
    await harness.fixture.whenStable();
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Hades');

    // With nothing focused, up is the page's scroll; from the answers, it says no end.
    const scroll = new KeyboardEvent('keydown', {
      key: 'ArrowUp',
      bubbles: true,
      cancelable: true,
    });
    document.body.dispatchEvent(scroll);
    expect(scroll.defaultPrevented).toBe(false);
    server.http.expectNone(() => true);
    press('ArrowUp', {}, answer(screen, 'finished'));
    (await server.request(`/games/${hades!.game_id}/endless`)).flush(
      standing({ endless_since: SINCE }),
    );
    await harness.fixture.whenStable();

    // The screen's main, where the focus is once the screen is shown, takes left and right.
    press('ArrowLeft', {}, screen.querySelector('main')!);
    (await server.request(`/games/${celeste!.game_id}/not-finished`)).flush(
      standing({ not_finished: { playtime_seconds: 19 * HOUR, at: SINCE } }),
    );
    await harness.fixture.whenStable();
    expect(text(screen, '[data-deck-done] h2')).toBe('Plus rien à confirmer');
  });

  it('answers no arrow pressed on what stands outside the deck', async () => {
    const [hades] = offered();
    const { harness, server, screen } = await open([hades!]);

    // The header's tabs, its menu: they keep their arrows.
    const tab = screen.querySelector<HTMLElement>('[data-tabs] a')!;
    for (const key of ['ArrowLeft', 'ArrowUp', 'ArrowRight']) {
      tab.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true, cancelable: true }));
    }
    tab.dispatchEvent(
      new KeyboardEvent('keydown', { key: 'z', ctrlKey: true, bubbles: true, cancelable: true }),
    );
    await harness.fixture.whenStable();
    server.http.expectNone(() => true);

    // A button of the deck is the deck's.
    answer(screen, 'endless').dispatchEvent(
      new KeyboardEvent('keydown', { key: 'ArrowRight', bubbles: true, cancelable: true }),
    );
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
  });

  it('takes the last answer back once the answers on their way are answered', async () => {
    const [hades, celeste] = offered();
    const { harness, server, screen } = await open([hades!, celeste!]);
    const undo = () => screen.querySelector<HTMLButtonElement>('[data-undo]')!;

    answer(screen, 'finished').click();
    TestBed.tick();
    undo().focus();
    undo().click();
    TestBed.tick();
    // It waits with the focus on it; pressed again, or the heart beside it, nothing more is asked.
    const heart = screen.querySelector<HTMLButtonElement>('[data-last-answer] [data-favourite]')!;
    for (const waiting of [undo(), heart]) {
      expect(waiting.getAttribute('aria-disabled')).toBe('true');
      expect(waiting.disabled).toBe(false);
      waiting.click();
    }
    expect(document.activeElement).toBe(undo());
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    const undone = await server.request(`/games/${hades!.game_id}/status`);
    expect(undone.request.method).toBe('DELETE');
    undone.flush(standing());
    await harness.fixture.whenStable();
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Hades');
    expect(screen.querySelector('[data-last-answer]')).toBeNull();
    // The button left with the answer: the one that gave it takes the focus.
    await vi.waitFor(() => expect(document.activeElement).toBe(answer(screen, 'finished')));

    // An answer refused meanwhile is not taken back, nor the one before it.
    answer(screen, 'finished').click();
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
    answer(screen, 'endless').click();
    TestBed.tick();
    undo().click();
    await server.refuse(`/games/${celeste!.game_id}/endless`, 503, 'database_unavailable');
    await harness.fixture.whenStable();
    server.http.expectNone(() => true);
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Celeste');
    expect(text(screen, '[data-refused]')).toBe(
      'Votre réponse n’a pas été enregistrée. Réessayez.',
    );
    expect(undo().getAttribute('aria-disabled')).toBeNull();
  });

  it('drags with the main button alone, and lets go of a mouse no longer held', async () => {
    const [hades] = offered();
    const { harness, server, screen } = await open([hades!]);

    // A right click: its menu may keep the release from the page.
    pointer(screen, 'pointerdown', 200, 1, 300, { button: 2, buttons: 2 });
    pointer(screen, 'pointermove', 400, 1, 300, { buttons: 0 });
    await harness.fixture.whenStable();
    expect(card(screen)!.hasAttribute('data-dragging')).toBe(false);
    expect(card(screen)!.getAttribute('data-leaning')).toBeNull();

    // Held, then its release lost: the next move finds nothing held, and the card comes back.
    pointer(screen, 'pointerdown', 200);
    pointer(screen, 'pointermove', 400);
    await harness.fixture.whenStable();
    expect(card(screen)!.getAttribute('data-leaning')).toBe('finished');
    pointer(screen, 'pointermove', 420, 1, 300, { buttons: 0 });
    pointer(screen, 'pointerup', 420);
    await harness.fixture.whenStable();
    server.http.expectNone(() => true);
    expect(card(screen)!.hasAttribute('data-dragging')).toBe(false);
    expect(card(screen)!.getAttribute('data-leaning')).toBeNull();
  });

  it('gives the focus back to the answers when the last answer is refused', async () => {
    const [hades] = offered();
    const { harness, server, screen } = await open([hades!]);
    const finished = answer(screen, 'finished');
    finished.focus();
    finished.click();
    const sent = await server.request(`/games/${hades!.game_id}/status`);
    await vi.waitFor(() =>
      expect(document.activeElement).toBe(screen.querySelector('[data-deck-done] h2')),
    );

    sent.flush(
      { error: { code: 'database_unavailable', message: 'In English, for the log.' } },
      { status: 503, statusText: '' },
    );
    await harness.fixture.whenStable();

    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Hades');
    expect(document.activeElement).toBe(answer(screen, 'finished'));
  });

  it('brings a swiped card back once its answer was refused', async () => {
    const [hades] = offered();
    const { harness, server, screen } = await open([hades!]);

    drag(screen, 200);
    await server.refuse(`/games/${hades!.game_id}/status`, 503, 'database_unavailable');
    await harness.fixture.whenStable();
    expect(text(screen, '[data-refused]')).toBe(
      'Votre réponse n’a pas été enregistrée. Réessayez.',
    );
    expect(card(screen)!.getAttribute('data-leaning')).toBeNull();
  });

  it('says a game never played keeps no time when "not finished" is refused for it', async () => {
    const [hades] = offered();
    const { harness, server, screen } = await open([hades!]);

    answer(screen, 'not_finished').click();
    await server.refuse(`/games/${hades!.game_id}/not-finished`, 409, 'not_played');
    await harness.fixture.whenStable();

    expect(screen.querySelector('[data-refused]')!.getAttribute('data-refused')).toBe('not_played');
    expect(text(screen, '[data-refused]')).toBe(
      'Ce jeu n’a jamais été joué : il n’y a pas de temps à garder comme « pas fini ».',
    );
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Hades');
  });

  it('leaves the card where it was when the browser takes the drag over', async () => {
    const [hades] = offered();
    const { harness, server, screen } = await open([hades!]);

    pointer(screen, 'pointerdown', 200);
    pointer(screen, 'pointermove', 400);
    pointer(screen, 'pointercancel', 400);
    await harness.fixture.whenStable();

    server.http.expectNone(() => true);
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Hades');
    expect(card(screen)!.getAttribute('data-leaning')).toBeNull();
  });

  it('takes the last answer back: the status set by hand before comes back', async () => {
    const [, celeste, factorio] = offered();
    const { harness, server, screen } = await open([celeste!, factorio!]);

    answer(screen, 'finished').click();
    (await server.request(`/games/${celeste!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();

    button(screen, 'Annuler').click();
    const undone = await server.request(`/games/${celeste!.game_id}/status`);
    expect(undone.request.method).toBe('PUT');
    // As it was, its date with it.
    expect(undone.request.body).toEqual({ status: 'to_play', since: SINCE });
    undone.flush(standing({ status: { value: 'to_play', set_by: 'hand', since: SINCE } }));
    await harness.fixture.whenStable();

    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Celeste');
    expect(text(screen, '[data-position]')).toBe('1 sur 2');
    expect(screen.querySelector('[data-last-answer]')).toBeNull();
  });

  it('takes back a finished with no status by hand, and the other answers, by taking them away', async () => {
    const [hades, , factorio] = offered();
    const { harness, server, screen } = await open([hades!, factorio!]);

    answer(screen, 'finished').click();
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
    button(screen, 'Annuler').click();
    const status = await server.request(`/games/${hades!.game_id}/status`);
    expect(status.request.method).toBe('DELETE');
    status.flush(standing());
    await harness.fixture.whenStable();

    answer(screen, 'endless').click();
    (await server.request(`/games/${hades!.game_id}/endless`)).flush(
      standing({ endless_since: SINCE }),
    );
    await harness.fixture.whenStable();
    button(screen, 'Annuler').click();
    const endless = await server.request(`/games/${hades!.game_id}/endless`);
    expect(endless.request.method).toBe('DELETE');
    endless.flush(standing());
    await harness.fixture.whenStable();

    answer(screen, 'not_finished').click();
    (await server.request(`/games/${hades!.game_id}/not-finished`)).flush(
      standing({ not_finished: { playtime_seconds: 46 * HOUR, at: SINCE } }),
    );
    await harness.fixture.whenStable();
    button(screen, 'Annuler').click();
    const notFinished = await server.request(`/games/${hades!.game_id}/not-finished`);
    expect(notFinished.request.method).toBe('DELETE');
    notFinished.flush(standing());
    await harness.fixture.whenStable();

    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Hades');
  });

  it('takes back a not finished by putting back the one given before', async () => {
    const earlier = { playtime_seconds: 10 * HOUR, at: '2026-10-01T10:00:00Z' };
    const [, celeste] = offered();
    const { harness, server, screen } = await open([{ ...celeste!, not_finished: earlier }]);

    answer(screen, 'not_finished').click();
    (await server.request(`/games/${celeste!.game_id}/not-finished`)).flush(
      standing({ not_finished: { playtime_seconds: 19 * HOUR, at: SINCE } }),
    );
    await harness.fixture.whenStable();
    button(screen, 'Annuler').click();
    const undone = await server.request(`/games/${celeste!.game_id}/not-finished`);
    expect(undone.request.method).toBe('PUT');
    expect(undone.request.body).toEqual(earlier);
    undone.flush(standing({ not_finished: earlier }));
    await harness.fixture.whenStable();

    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Celeste');
  });

  it('says a game never played keeps no time when putting back a not finished is refused', async () => {
    const earlier = { playtime_seconds: 10 * HOUR, at: '2026-10-01T10:00:00Z' };
    const [, celeste] = offered();
    const { harness, server, screen } = await open([{ ...celeste!, not_finished: earlier }]);

    answer(screen, 'not_finished').click();
    (await server.request(`/games/${celeste!.game_id}/not-finished`)).flush(
      standing({ not_finished: { playtime_seconds: 19 * HOUR, at: SINCE } }),
    );
    await harness.fixture.whenStable();
    button(screen, 'Annuler').click();
    await server.refuse(`/games/${celeste!.game_id}/not-finished`, 409, 'not_played');
    await harness.fixture.whenStable();

    expect(screen.querySelector('[data-refused]')!.getAttribute('data-refused')).toBe('not_played');
    expect(text(screen, '[data-refused]')).toBe(
      'Ce jeu n’a jamais été joué : il n’y a pas de temps à garder comme « pas fini ».',
    );
  });

  it('offers a game said finished as a favourite, the deck going on, and takes it back', async () => {
    const [hades, celeste, factorio] = offered();
    const { harness, server, screen } = await open([hades!, celeste!, factorio!]);
    const heart = () =>
      screen.querySelector<HTMLButtonElement>('[data-last-answer] [data-favourite]');

    answer(screen, 'not_finished').click();
    (await server.request(`/games/${hades!.game_id}/not-finished`)).flush(
      standing({ not_finished: { playtime_seconds: 46 * HOUR, at: SINCE } }),
    );
    await harness.fixture.whenStable();
    // Only a game said finished.
    expect(heart()).toBeNull();

    answer(screen, 'finished').click();
    (await server.request(`/games/${celeste!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
    expect(heart()!.textContent.trim()).toBe('Coup de cœur');
    expect(heart()!.getAttribute('aria-pressed')).toBe('false');
    // The next card is already there.
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Factorio');

    heart()!.click();
    const loved = await server.request(`/games/${celeste!.game_id}/favourite`);
    expect(loved.request.method).toBe('PUT');
    loved.flush(standing({ favourite_since: SINCE }));
    await harness.fixture.whenStable();
    expect(heart()!.getAttribute('aria-pressed')).toBe('true');

    heart()!.click();
    const unloved = await server.request(`/games/${celeste!.game_id}/favourite`);
    expect(unloved.request.method).toBe('DELETE');
    unloved.flush(standing());
    await harness.fixture.whenStable();
    expect(heart()!.getAttribute('aria-pressed')).toBe('false');
  });

  it('takes a heart given with a finished back with it', async () => {
    const [hades, , factorio] = offered();
    const { harness, server, screen } = await open([hades!, factorio!]);

    answer(screen, 'finished').click();
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
    screen.querySelector<HTMLButtonElement>('[data-last-answer] [data-favourite]')!.click();
    (await server.request(`/games/${hades!.game_id}/favourite`)).flush(
      standing({ favourite_since: SINCE }),
    );
    await harness.fixture.whenStable();

    button(screen, 'Annuler').click();
    // The heart first, then the status.
    const heart = await server.request(`/games/${hades!.game_id}/favourite`);
    expect(heart.request.method).toBe('DELETE');
    server.http.expectNone(`/api/v1/games/${hades!.game_id}/status`);
    heart.flush(standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }));
    const status = await server.request(`/games/${hades!.game_id}/status`);
    expect(status.request.method).toBe('DELETE');
    status.flush(standing());
    await harness.fixture.whenStable();

    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Hades');
    expect(screen.querySelector('[data-last-answer]')).toBeNull();
  });

  it('puts a heart taken with a finished back with its date', async () => {
    const LOVED = '2025-03-01T10:00:00Z';
    const [hades, , factorio] = offered();
    const { harness, server, screen } = await open([
      { ...hades!, favourite_since: LOVED },
      factorio!,
    ]);

    answer(screen, 'finished').click();
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({
        status: { value: 'finished', set_by: 'hand', since: SINCE },
        favourite_since: LOVED,
      }),
    );
    await harness.fixture.whenStable();
    screen.querySelector<HTMLButtonElement>('[data-last-answer] [data-favourite]')!.click();
    const unloved = await server.request(`/games/${hades!.game_id}/favourite`);
    expect(unloved.request.method).toBe('DELETE');
    unloved.flush(standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }));
    await harness.fixture.whenStable();

    button(screen, 'Annuler').click();
    const heart = await server.request(`/games/${hades!.game_id}/favourite`);
    expect(heart.request.method).toBe('PUT');
    expect(heart.request.body).toEqual({ since: LOVED });
    heart.flush(standing({ favourite_since: LOVED }));
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ favourite_since: LOVED }),
    );
    await harness.fixture.whenStable();

    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Hades');
  });

  it('keeps the answer when the heart could not be taken back with it, nothing else asked', async () => {
    const [hades, , factorio] = offered();
    const { harness, server, screen } = await open([hades!, factorio!]);

    answer(screen, 'finished').click();
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
    screen.querySelector<HTMLButtonElement>('[data-last-answer] [data-favourite]')!.click();
    (await server.request(`/games/${hades!.game_id}/favourite`)).flush(
      standing({ favourite_since: SINCE }),
    );
    await harness.fixture.whenStable();

    button(screen, 'Annuler').click();
    await server.refuse(`/games/${hades!.game_id}/favourite`, 503, 'database_unavailable');
    await harness.fixture.whenStable();

    server.http.expectNone(`/api/v1/games/${hades!.game_id}/status`);
    expect(text(screen, '[data-refused]')).toBe(
      'Votre réponse n’a pas pu être annulée. Réessayez.',
    );
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Factorio');
    expect(
      screen.querySelector('[data-last-answer] [data-favourite]')!.getAttribute('aria-pressed'),
    ).toBe('true');
  });

  it('waits for a heart on its way before another press', async () => {
    const [hades, , factorio] = offered();
    const { harness, server, screen } = await open([hades!, factorio!]);

    answer(screen, 'finished').click();
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
    const heart = () =>
      screen.querySelector<HTMLButtonElement>('[data-last-answer] [data-favourite]')!;

    heart().click();
    // Not whenStable: it waits for the request on its way.
    await vi.waitFor(() => expect(heart().getAttribute('aria-disabled')).toBe('true'));
    heart().click();
    // One request alone: the second press is not sent.
    const loved = await server.request(`/games/${hades!.game_id}/favourite`);
    expect(loved.request.method).toBe('PUT');
    loved.flush(standing({ favourite_since: SINCE }));
    await harness.fixture.whenStable();
    server.http.expectNone(`/api/v1/games/${hades!.game_id}/favourite`);
    expect(heart().getAttribute('aria-pressed')).toBe('true');
    expect(heart().hasAttribute('aria-disabled')).toBe(false);
  });

  it('leaves a refused answer said when a heart is pressed', async () => {
    const [hades, celeste] = offered();
    const { harness, server, screen } = await open([hades!, celeste!]);

    answer(screen, 'finished').click();
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
    answer(screen, 'endless').click();
    await server.refuse(`/games/${celeste!.game_id}/endless`, 503, 'database_unavailable');
    await harness.fixture.whenStable();
    expect(text(screen, '[data-refused]')).toBe(
      'Votre réponse n’a pas été enregistrée. Réessayez.',
    );

    screen.querySelector<HTMLButtonElement>('[data-last-answer] [data-favourite]')!.click();
    (await server.request(`/games/${hades!.game_id}/favourite`)).flush(
      standing({ favourite_since: SINCE }),
    );
    await harness.fixture.whenStable();
    expect(text(screen, '[data-refused]')).toBe(
      'Votre réponse n’a pas été enregistrée. Réessayez.',
    );
  });

  it('says a heart was not kept, and shows it as it was', async () => {
    const [hades] = offered();
    const { harness, server, screen } = await open([hades!]);

    answer(screen, 'finished').click();
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
    const heart = screen.querySelector<HTMLButtonElement>('[data-last-answer] [data-favourite]')!;
    heart.click();
    await server.refuse(`/games/${hades!.game_id}/favourite`, 503, 'database_unavailable');
    await harness.fixture.whenStable();

    expect(text(screen, '[data-refused]')).toBe(
      'Le coup de cœur n’a pas pu être changé. Réessayez.',
    );
    expect(heart.getAttribute('aria-pressed')).toBe('false');
  });

  it('says an answer was not kept, and leaves the card to answer again', async () => {
    const [hades] = offered();
    const { harness, server, screen } = await open([hades!]);

    answer(screen, 'finished').click();
    await server.refuse(`/games/${hades!.game_id}/status`, 503, 'database_unavailable');
    await harness.fixture.whenStable();

    expect(text(screen, '[data-refused]')).toBe(
      'Votre réponse n’a pas été enregistrée. Réessayez.',
    );
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Hades');
    expect(answer(screen, 'finished').disabled).toBe(false);

    answer(screen, 'finished').click();
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
    expect(screen.querySelector('[data-refused]')).toBeNull();
    expect(text(screen, '[data-deck-done] h2')).toBe('Plus rien à confirmer');
  });

  it('says there is none to confirm, and leads back home', async () => {
    const { screen } = await open([]);

    expect(text(screen, '[data-deck-done] h2')).toBe('Aucun jeu à confirmer');
    expect(screen.querySelector('[data-tally]')).toBeNull();
    expect(screen.querySelector('[data-home]')?.getAttribute('href')).toBe('/');
  });

  it('says the list could not be read, and asks again on request', async () => {
    const [hades] = offered();
    const { harness, server, screen } = await open(null);

    expect(text(screen, '[data-list-refused] rs-banner')).toBe(
      'La base de données ne répond pas. Réessayez dans un instant.',
    );
    button(screen, 'Réessayer').click();
    await server.answer(LIST, { games: [hades!] });
    await harness.fixture.whenStable();
    expect(text(screen, '[data-deck-card] [data-name]')).toBe('Hades');
  });

  it('says the deck in English too', async () => {
    const [hades] = offered();
    const { harness, server, screen } = await open([hades!], 'en');

    expect(text(screen, 'h1')).toBe('Maybe finished');
    expect(text(screen, '[data-position]')).toBe('1 of 1');
    expect(text(screen, '[data-played] .text-muted')).toBe('played');
    expect(text(screen, '[data-normally]')).toBe('usually 23 h');
    expect(answer(screen, 'not_finished').textContent.trim()).toBe('Not finished');
    expect(answer(screen, 'endless').textContent.trim()).toBe('No end');

    answer(screen, 'finished').click();
    (await server.request(`/games/${hades!.game_id}/status`)).flush(
      standing({ status: { value: 'finished', set_by: 'hand', since: SINCE } }),
    );
    await harness.fixture.whenStable();
    expect(text(screen, '[data-last-answer] span')).toBe('Hades: finished.');
    expect(text(screen, '[data-tally]')).toBe('1 game finished');
  });
});

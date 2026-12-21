import type { Member } from '@respawn/data';
import { TEST_ACCOUNT, TEST_LINKED_ACCOUNT } from '@respawn/data/testing';
import { start, text } from '@app/testing/app-testing';
import { told } from '@app/testing/linked-accounts';
import '../../layout/shell';
import './members';

const SAM: Member = {
  account_id: 'sam',
  display_name: 'Sam',
  library: true,
  opinions: false,
  activity: true,
};

const LEA: Member = {
  account_id: 'lea',
  display_name: 'Léa',
  library: false,
  opinions: true,
  activity: false,
};

describe('Members', () => {
  async function open(
    answer: (server: Awaited<ReturnType<typeof start>>['server']) => Promise<void>,
  ) {
    const { harness, server, arrived, screen } = await start('/members');
    await server.answer('/me', TEST_ACCOUNT);
    await arrived;
    await server.answer('/linked-accounts', told([TEST_LINKED_ACCOUNT]));
    await answer(server);
    await harness.fixture.whenStable();
    return { harness, server, screen };
  }

  beforeEach(() => localStorage.clear());

  it('lists who shares what, and leads to a library only where it is shared', async () => {
    const { server, screen } = await open((server) =>
      server.answer('/members', { members: [LEA, SAM] }),
    );

    const rows = [...screen.querySelectorAll('[data-member]')];
    const [lea, sam] = [rows[0]!, rows[1]!];
    expect(rows.map((row) => text(row, '[data-member-shares]'))).toEqual([
      'Avis',
      'Bibliothèque Activité',
    ]);
    expect(lea.querySelector('[data-member-link]')).toBeNull();
    expect(text(lea, '[data-member-no-library]')).toBe(
      'Ne partage pas sa bibliothèque : rien à ouvrir pour l’instant.',
    );
    expect(sam.querySelector('a[data-member-link]')?.getAttribute('href')).toBe('/members/sam');
    expect(screen.querySelector('[aria-current="page"]')?.textContent.trim()).toBe('Membres');
    server.http.verify();
  });

  it('says when nobody shares anything', async () => {
    const { server, screen } = await open((server) => server.answer('/members', { members: [] }));

    expect(text(screen, '[data-empty]')).toBe(
      'Personne ne partage encore rien avec vous. Ce qu’un membre partage s’affiche ici.',
    );
    server.http.verify();
  });

  it('says a failure, and asks again on a retry', async () => {
    const { harness, server, screen } = await open((server) =>
      server.refuse('/members', 500, 'internal_error'),
    );

    expect(screen.querySelector('rs-query-failure')).not.toBeNull();
    screen.querySelector<HTMLButtonElement>('rs-query-failure button')!.click();
    await server.answer('/members', { members: [SAM] });
    await harness.fixture.whenStable();
    expect(screen.querySelectorAll('[data-member]')).toHaveLength(1);
    server.http.verify();
  });
});

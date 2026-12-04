import { Component, input } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { SegmentedBar } from '@respawn/ui';
import type { ProposalView } from '@app/games/next-game';

/** How many steps a feature's gauge has: the strongest feature fills them all. */
const STEPS = 10;

/** The translation function of a template (`*transloco="let t"`). */
type Translate = (key: string, values?: Record<string, unknown>) => string;

/**
 * Why a game is proposed to play next, as the home and the records page say it: its length or
 * where it was left, the games played it is close to ("Like ELDEN RING (174 h)"), and the
 * features that weigh most in its score, each with a gauge against the strongest one.
 */
@Component({
  selector: 'rs-proposal-reason',
  imports: [TranslocoDirective, SegmentedBar],
  templateUrl: './proposal-reason.html',
})
export class ProposalReason {
  readonly proposal = input.required<ProposalView>();

  protected readonly steps = STEPS;

  /** A game played the proposal is close to, with its time when the store told it. */
  protected liked(t: Translate, index: number): string {
    const like = this.proposal().like[index];
    if (!like) return '';
    const name = like.name ?? t('game.unnamed');
    return like.time
      ? t('next.like.game', { name, time: t(like.time.key, { count: like.time.count }) })
      : name;
  }
}

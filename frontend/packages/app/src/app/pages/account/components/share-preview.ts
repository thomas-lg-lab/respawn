import { Component, computed, input } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { Cover, Ribbon } from '@respawn/ui';
import { agoInSentence, saidPlaytime } from '@app/format/format';
import type { PreviewGame } from '@app/sharing/share-preview';

/** Which scopes are shared, as the switches beside it say. */
export interface SharedScopes {
  readonly library: boolean;
  readonly opinions: boolean;
  readonly activity: boolean;
}

/**
 * One of the owner's games as a member of the group would see it, each shared scope adding
 * its part: the time played, the heart and the status set by hand, the last session and the
 * status followed from play. A picture of the switches, not something to act on: it is not
 * heard, the switches say it all.
 */
@Component({
  selector: 'rs-share-preview',
  imports: [TranslocoDirective, Cover, Ribbon],
  host: { 'aria-hidden': 'true' },
  templateUrl: './share-preview.html',
})
export class SharePreview {
  readonly game = input.required<PreviewGame>();
  readonly shared = input.required<SharedScopes>();
  readonly language = input.required<string>();
  /** The moment "how long ago" is counted from. */
  readonly now = input.required<number>();

  protected readonly nothing = computed(() => {
    const { library, opinions, activity } = this.shared();
    return !library && !opinions && !activity;
  });

  protected readonly playtime = computed(() => {
    const seconds = this.game().playtime;
    return seconds === null ? null : saidPlaytime(seconds, this.language());
  });

  protected readonly lastPlayed = computed(() => {
    const at = this.game().lastPlayedAt;
    return at === null ? null : agoInSentence(at, this.now(), this.language());
  });
}

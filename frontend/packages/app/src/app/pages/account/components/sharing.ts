import { Component, computed, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import type { ShareChange, ShareScope, Shares } from '@respawn/data';
import { Banner, Card, Switch } from '@respawn/ui';
import type { PreviewGame } from '@app/sharing/share-preview';
import { type SharedScopes, SharePreview } from './share-preview';

/** The scopes, in the order they are offered. */
const SCOPES: readonly ShareScope[] = ['library', 'opinions', 'activity'];

/**
 * What the account shares with its group: three switches, each private until turned on, and
 * beside them one of the owner's games as a member would see it. Who the group is, is said
 * above them: everyone on the instance, by name.
 */
@Component({
  selector: 'rs-sharing',
  imports: [TranslocoDirective, Banner, Card, Switch, SharePreview],
  templateUrl: './sharing.html',
})
export class Sharing {
  readonly shares = input.required<Shares>();
  /** The game drawn beside the switches; none for an empty library. */
  readonly preview = input<PreviewGame | null>(null);
  readonly language = input.required<string>();
  readonly now = input.required<number>();
  /** While a change is on its way: the switches wait. */
  readonly busy = input(false);
  /** Why the last change was refused, as a translation key; none when it was not. */
  readonly failure = input<string | null>(null);

  readonly changed = output<ShareChange>();

  protected readonly scopes = SCOPES;

  protected readonly shared = computed<SharedScopes>(() => {
    const on = (scope: ShareScope) =>
      this.shares().scopes.some((each) => each.scope === scope && each.shared);
    return { library: on('library'), opinions: on('opinions'), activity: on('activity') };
  });

  /** The other members, as the language lists names: "Sam, Léa et Max". */
  protected readonly members = computed(() =>
    new Intl.ListFormat(this.language(), { type: 'conjunction' }).format(
      this.shares().group.members,
    ),
  );

  protected toggle(scope: ShareScope): void {
    if (this.busy()) return;
    this.changed.emit({ scope, shared: !this.shared()[scope] });
  }
}

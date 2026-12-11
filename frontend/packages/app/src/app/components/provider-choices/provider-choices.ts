import { Component, input, output } from '@angular/core';
import { TranslocoDirective } from '@jsverse/transloco';
import { Button } from '@respawn/ui';

/** A provider as this list shows it: its label, and the address that starts a sign-in through it. */
export interface ProviderChoice {
  readonly name: string;
  readonly label: string;
  readonly address: string;
}

/**
 * The sign-in providers of the instance, one link each. A sign-in through a provider is a
 * navigation, to the API and on to the provider: these are links, not buttons that call.
 * `separated` puts an "or" above them, under a form of the screen.
 *
 * With `askFirst`, a press does not leave at once: `chosen` says which provider, and the
 * screen leaves once it has done what had to come first (holding an invitation). Meanwhile,
 * `waiting`, the links wait.
 */
@Component({
  selector: 'rs-provider-choices',
  imports: [TranslocoDirective, Button],
  templateUrl: './provider-choices.html',
})
export class ProviderChoices {
  readonly providers = input.required<readonly ProviderChoice[]>();
  readonly separated = input(false);
  readonly askFirst = input(false);
  readonly waiting = input(false);

  readonly chosen = output<ProviderChoice>();

  protected choose(event: MouseEvent, provider: ProviderChoice): void {
    if (!this.askFirst()) return;
    event.preventDefault();
    if (!this.waiting()) this.chosen.emit(provider);
  }

  /**
   * A middle press would open the address in another tab, past what had to come first: it is
   * taken as a press. "Open in a new tab" from the browser's menu cannot be caught; that tab
   * comes back to the screen without what had to come first, and the screen says what the
   * provider answered.
   */
  protected chooseAux(event: MouseEvent, provider: ProviderChoice): void {
    if (event.button === 1) this.choose(event, provider);
  }
}

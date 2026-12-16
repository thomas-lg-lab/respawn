import { Component, input, linkedSignal, output } from '@angular/core';
import { FormField, FormRoot, form, maxLength, required } from '@angular/forms/signals';
import { TranslocoDirective } from '@jsverse/transloco';
import type { DisplayNameRequest } from '@respawn/data';
import { Banner, Button, Card, TextField } from '@respawn/ui';
import { fieldErrorKey } from '@app/forms/field-error';
import type { AccountNotice } from './linked-account';

/** The name the owner typed, and the way to say how it was kept: the field then shows it so. */
export interface NewDisplayName {
  readonly body: DisplayNameRequest;
  readonly changed: (kept: string) => void;
}

/**
 * The name the other members see of the account, to change. The field follows the name the
 * account has until something else is typed, which only its owner takes away. Changing it, and
 * saying what came of it, is the screen's.
 */
@Component({
  selector: 'rs-display-name-form',
  imports: [TranslocoDirective, FormField, FormRoot, Banner, Button, Card, TextField],
  templateUrl: './display-name-form.html',
})
export class DisplayNameForm {
  readonly name = input.required<string>();
  readonly pending = input(false);
  readonly notice = input<AccountNotice | null>(null);
  readonly submitted = output<NewDisplayName>();
  /** Something was typed: what was said of the name before is no longer about this one. */
  readonly edited = output<void>();

  protected readonly fieldErrorKey = fieldErrorKey;

  private readonly model = linkedSignal<string, DisplayNameRequest>({
    source: this.name,
    computation: (name, previous) =>
      previous && previous.value.display_name !== previous.source
        ? previous.value
        : { display_name: name },
  });

  // The maximum length is the API's own limit; a longer value could only be refused.
  protected readonly form = form(
    this.model,
    (path) => {
      required(path.display_name);
      maxLength(path.display_name, 100);
    },
    {
      submission: {
        // Reached only with every rule met. Nothing while a change is on its way: the button
        // waits rather than drops the focus.
        action: () => {
          if (!this.pending()) {
            const body = this.model();
            this.submitted.emit({
              body,
              changed: (kept) => {
                // What was typed since the request left stays.
                if (this.model().display_name === body.display_name) {
                  this.model.set({ display_name: kept });
                }
              },
            });
          }
          return Promise.resolve();
        },
        onInvalid: (field) => field().errorSummary()[0]?.fieldTree().focusBoundControl(),
      },
    },
  );
}

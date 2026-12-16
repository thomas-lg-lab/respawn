import { Component, input, linkedSignal, output } from '@angular/core';
import { FormField, FormRoot, form, maxLength, required } from '@angular/forms/signals';
import { TranslocoDirective } from '@jsverse/transloco';
import type { DisplayNameRequest } from '@respawn/data';
import { Banner, Button, Card, TextField } from '@respawn/ui';
import { fieldErrorKey } from '@app/forms/field-error';
import type { AccountNotice } from './linked-account';

/**
 * The name the other members see of the account, to change. The field starts from the name the
 * account has, and takes the new one once it is kept. Changing it, and saying what came of it,
 * is the screen's.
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
  readonly submitted = output<DisplayNameRequest>();

  protected readonly fieldErrorKey = fieldErrorKey;

  private readonly model = linkedSignal<DisplayNameRequest>(() => ({ display_name: this.name() }));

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
          if (!this.pending()) this.submitted.emit(this.model());
          return Promise.resolve();
        },
        onInvalid: (field) => field().errorSummary()[0]?.fieldTree().focusBoundControl(),
      },
    },
  );
}

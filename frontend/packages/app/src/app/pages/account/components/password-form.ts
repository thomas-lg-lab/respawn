import { Component, input, output, signal } from '@angular/core';
import { FormField, FormRoot, form, maxLength, minLength, required } from '@angular/forms/signals';
import { TranslocoDirective } from '@jsverse/transloco';
import type { PasswordRequest } from '@respawn/data';
import { Banner, Button, Card, TextField } from '@respawn/ui';
import { fieldErrorKey } from '@app/forms/field-error';
import type { AccountNotice } from './linked-account';

/** The two passwords the owner typed, and the way to say the change was made: the form then lets go of them. */
export interface NewPassword {
  readonly passwords: PasswordRequest;
  readonly changed: () => void;
}

/**
 * A new password for the account, proven by the one it has. It checks what can be checked
 * here, then hands the two over and forgets them once told that the change was made: after
 * a refusal they are still there to correct. Changing it, and saying what came of it, is the
 * screen's.
 */
@Component({
  selector: 'rs-password-form',
  imports: [TranslocoDirective, FormField, FormRoot, Banner, Button, Card, TextField],
  templateUrl: './password-form.html',
})
export class PasswordForm {
  /** The shortest password the instance accepts. */
  readonly passwordMinLength = input.required<number>();
  /** While the change is on its way: the button waits. */
  readonly pending = input(false);
  /** What came of the last change asked. */
  readonly notice = input<AccountNotice | null>(null);
  readonly submitted = output<NewPassword>();

  protected readonly fieldErrorKey = fieldErrorKey;

  private readonly model = signal<PasswordRequest>({ current_password: '', new_password: '' });

  // The maximum length is the API's own limit; a longer value could only be refused.
  protected readonly form = form(
    this.model,
    (path) => {
      required(path.current_password);
      maxLength(path.current_password, 256);
      required(path.new_password);
      minLength(path.new_password, () => this.passwordMinLength());
      maxLength(path.new_password, 256);
    },
    {
      submission: {
        // Reached only with every rule met. Nothing while a change is on its way: the button
        // waits rather than drops the focus.
        action: () => {
          if (!this.pending()) {
            this.submitted.emit({
              passwords: this.model(),
              changed: () => this.form().reset({ current_password: '', new_password: '' }),
            });
          }
          return Promise.resolve();
        },
        onInvalid: (field) => field().errorSummary()[0]?.fieldTree().focusBoundControl(),
      },
    },
  );
}

import { Component, booleanAttribute, input } from '@angular/core';

/**
 * A switch: something on or off that takes effect when pressed, with no button to confirm it.
 * Its state is said with `aria-checked`; its name is what it holds, hidden when the same
 * words are written beside it (`sr-only`), and what it does may be pointed to with
 * `aria-describedby`. While what it asked is on its way it waits: `aria-disabled`, never
 * `disabled`, which would drop the focus.
 */
@Component({
  selector: 'button[rsSwitch]',
  host: {
    type: 'button',
    role: 'switch',
    '[attr.aria-checked]': 'checked()',
  },
  template: `<span class="track" aria-hidden="true"><span class="thumb"></span></span
    ><ng-content />`,
  styleUrl: './switch.css',
})
export class Switch {
  readonly checked = input(false, { transform: booleanAttribute });
}

import { Component } from '@angular/core';

/**
 * What opens over the page beside the control that shows it (a menu, a choice): a raised
 * surface that comes in from above. Where it stands and how wide it is are the caller's, like
 * the origin it grows from (`origin-top-left`); a fill of its own (`bg-surface-2`) wins too.
 *
 *     <section rsDisclosurePanel rsOverlay class="top-full right-0 mt-2 w-80">…</section>
 */
@Component({
  selector: '[rsOverlay]',
  template: `<ng-content />`,
  styleUrl: './overlay.css',
})
export class Overlay {}

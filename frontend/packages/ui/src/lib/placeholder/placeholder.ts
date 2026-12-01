import { Component, input } from '@angular/core';

/**
 * The place of something on its way, said once: `label` tells screen readers what is awaited.
 * What it holds is drawn to the size of what will stand there and must hide itself from them,
 * as `rs-skeleton` does; this element hides nothing. Its layout is the caller's, set on the
 * element like any other block's.
 *
 *     <rs-placeholder class="grid grid-cols-2 gap-4" [label]="t('home.loading')">
 *       <rs-skeleton class="h-40" />
 *       <rs-skeleton class="h-40" />
 *     </rs-placeholder>
 */
@Component({
  selector: 'rs-placeholder',
  host: { role: 'status' },
  templateUrl: './placeholder.html',
  styleUrl: './placeholder.css',
})
export class Placeholder {
  /** What is awaited, heard and not shown. */
  readonly label = input.required<string>();
}

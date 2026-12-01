import { Component } from '@angular/core';
import { LucideChevronLeft } from '@lucide/angular';

/**
 * The way back to the screen a page was reached from, above its content, on the link itself:
 * `<a rsBackLink routerLink="/">Home</a>`. Its words, the screen's name, are the caller's; it
 * stands at the start of its column, its words in line with the content under it.
 */
@Component({
  selector: 'a[rsBackLink]',
  imports: [LucideChevronLeft],
  template: `<svg lucideChevronLeft class="icon"></svg><ng-content />`,
  styleUrl: './back-link.css',
})
export class BackLink {}

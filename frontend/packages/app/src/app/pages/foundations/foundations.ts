import { Component, computed, inject, signal } from '@angular/core';
import { FormField, FormRoot, email, form, required } from '@angular/forms/signals';
import { RouterLink } from '@angular/router';
import { TranslocoDirective, provideTranslocoScope } from '@jsverse/transloco';
import { LucideRefreshCw } from '@lucide/angular';
import {
  Avatar,
  BackLink,
  Banner,
  Button,
  Card,
  ChartColumn,
  ColumnChart,
  Cover,
  Disclosure,
  DisclosurePanel,
  DisclosureTrigger,
  Hero,
  Label,
  Logo,
  Overlay,
  Pill,
  PillGroup,
  Placeholder,
  SearchField,
  SegmentedBar,
  Select,
  Skeleton,
  StatTile,
  Switch,
  Tab,
  TextField,
} from '@respawn/ui';
import { formatCount } from '@app/format/format';
import { DisplaySettings } from '@app/settings/display-settings';
import { SettingsChoices } from '@app/components/settings-choices/settings-choices';
import { fieldErrorKey } from '@app/forms/field-error';
import { LanguageSetting } from '@app/i18n/language';

const FILTERS = ['all', 'recent', 'never'] as const;
type Filter = (typeof FILTERS)[number];

/**
 * The proof of the foundations: the type styles and every base component of `@respawn/ui`,
 * with the three settings that change them. Not a screen of the app: it is in the development
 * build only (`dev-routes.ts`), at an address nothing links to, and needs no session. A base
 * component added to `@respawn/ui` is shown here too.
 *
 * Its sentences are a scope of their own (`i18n/` beside it, read as `foundations.*`), fetched
 * by this screen alone: the translations every visitor loads do not carry them.
 */
@Component({
  selector: 'rs-foundations',
  imports: [
    TranslocoDirective,
    RouterLink,
    BackLink,
    Overlay,
    Placeholder,
    FormField,
    FormRoot,
    Avatar,
    Banner,
    Button,
    Card,
    ChartColumn,
    ColumnChart,
    Cover,
    Disclosure,
    DisclosurePanel,
    DisclosureTrigger,
    Hero,
    Label,
    Logo,
    Pill,
    PillGroup,
    SearchField,
    SegmentedBar,
    Select,
    Skeleton,
    StatTile,
    Switch,
    Tab,
    TextField,
    SettingsChoices,
    LucideRefreshCw,
  ],
  providers: [
    provideTranslocoScope({
      scope: 'foundations',
      loader: { fr: () => import('./i18n/fr.json'), en: () => import('./i18n/en.json') },
    }),
  ],
  host: { class: 'mx-auto block max-w-7xl px-4 py-6 wide:px-10 wide:py-10' },
  templateUrl: './foundations.html',
})
export class Foundations {
  protected readonly display = inject(DisplaySettings);
  protected readonly language = inject(LanguageSetting);

  protected readonly filters = FILTERS;
  protected readonly filter = signal<Filter>('all');
  protected readonly fieldErrorKey = fieldErrorKey;

  // Sample values: the screen has no data of its own.
  protected readonly hours = 142;
  protected readonly hoursScale = 200;
  protected readonly yearsScale = 888;
  protected readonly years = [
    { label: '2024', hours: 612 },
    { label: '2025', hours: 888 },
  ];
  protected readonly person = 'Élodie';
  private readonly games = 1276;
  protected readonly heroHue = 270;
  protected readonly hues = [24, 150, 270];
  protected readonly search = signal('');
  protected readonly switchedOn = signal(true);

  /** Grouped as the language groups its digits. */
  protected readonly gamesCount = computed(() => formatCount(this.games, this.language.current()));

  // A form that sends nothing: leave a field empty, or submit, to see the error state.
  protected readonly sample = form(
    signal({ name: '', email: '' }),
    (path) => {
      required(path.name);
      required(path.email);
      email(path.email);
    },
    { submission: { action: () => Promise.resolve() } },
  );
}

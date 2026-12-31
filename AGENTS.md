# Working on this repository (humans and agents)

- **Trunk-based.** `main` is the only long-lived branch. Work on a short-lived branch and open one
  PR into `main`; it is squash-merged once the required checks pass. Never push to `main`.
- **Signed commits.** The ruleset requires a verified signature on every commit of a PR, not only
  on the squash commit: sign with an SSH or GPG key registered on GitHub as a signing key. Commits
  made through the GitHub API or web UI (Renovate, the merge button) are signed by GitHub.
- **Merging is not releasing.** `main` builds the `edge` image; only a published release (a `v*`
  tag, from the draft release) builds `latest`.
- **Shared workflows.** PR conventions, release notes, the image build and registry cleanup call the reusable
  workflows of `thomas-lg-lab/.github` at a version tag; change them there, not here.
- **PR titles follow Conventional Commits** (`type(scope): summary`, commitlint types, `!` for a breaking
  change): checked by the required `conventions / title` check; the label and the release notes come from it.
- **Issues and PR descriptions** follow the organisation's defaults in `thomas-lg-lab/.github`
  (issue forms, PR template, and how to fill them in its README); they are not in this repository.
  Fill every section that applies, delete the others, and say how the change was tested. An issue
  opened through the API or `gh` skips the forms: use the same sections and set the issue type
  (`gh api repos/OWNER/REPO/issues -f title=... -f body=... -f type=Task`, or `Bug`, `Feature`).
- **Dependencies** are updated by Renovate (shared config in `thomas-lg-lab/renovate-config`); do not
  bump them by hand in a feature PR. Security fixes arrive as `security` PRs at any time.
- **Supply chain.** Actions are pinned to commit SHAs and images to digests; keep it that way when
  adding one (Renovate keeps them current).
- **Secrets** never go in the repository, in a commit message or in a log.
- Technical files are written in English.

## This project

- **Layout.** `backend/`, .NET 11, split by responsibility: `Respawn.Host` (composition only: `Program.cs`, the
  HTTP pipeline, the front's files served from `wwwroot/`, which only the image fills), `Respawn.Persistence` (the database connection, opened and
  migrated in the background from the start), `Respawn.SharedKernel` (the error format,
  the database contracts, what a navigation may come back to, a query's closed list of words; no package), and one hexagonal module per responsibility under `Modules/`. Today
  `Modules/Accounts`: `Respawn.Accounts` (the core: use cases and ports, no package), `.Infrastructure` (EF Core
  and its migrations, ASP.NET Core Identity), `.Api` (the controllers, the session cookie, the sign-in through a provider, and `AccountsUpkeep`, the hourly schedule that deletes the expired sessions and the ended invitations and puts every account back in the default group, which nothing else does but the creation of an account, for its own);
  and `Modules/Games`, the same three projects: the catalogue (a game as one record whatever the store), the
  linked store accounts (their keys sealed again while the instance's encryption key is changed, `EncryptionKeyScheduler` in `.Api`), the sources' answers kept untouched (a linked account's for good, its history; the instance's own for 90 days, `SnapshotRetentionService`, and `SnapshotRetentionScheduler` in `.Api`), ownership and playtime, what each game gained by
  each reading (written with the reading, and again for the readings after one recorded late: the history adds
  those up and never compares readings at a request), and the sync (what is
  due and what a run becomes are the core's, `SyncService`; the timer that asks every few minutes is an
  inbound adapter, `SyncScheduler` in `.Api`; tests set the clock and run a turn by hand; a reading made on
  request wakes the schedules that work from a library, `IScheduleWake`, and a wishlist read wakes the
  prices', `IPriceWake`, both of which the tests replace with one no schedule hears, `NoWake`), and the import of a
  store's yearly reviews, apart from the sync and never needed by it (`YearReviewService`, and
  `YearReviewScheduler` in `.Api`), the reading of the stores' wishlists, once a day and apart from the sync too (`WishlistService`, and
  `WishlistScheduler` in `.Api`: a wished game is a store entry of the catalogue, the wish kept apart from ownership, weighed at each read against the library's taste by `NextGamesRanking.Outside`, beside the owned games never launched that are close to it, `NextGamesRanking.Unplayed`), the wished games' prices, per country, the account's or the instance's, apart from both (`PriceService`, and `PriceScheduler` in `.Api`: the price as it stands and each price a game had, only its changes), and the covers (`CoverService`: given a data directory, an image is asked of a source the first time it
  is asked for and kept as a file, `IImageStore` and its `FileImageStore`, named by kind, source and key, never
  by the game; without one, asked at each request and passed on; where a store says a cover is, a short
  text, is asked on a schedule of its own, `CoverScheduler` in `.Api`, never by the sync; the cover an
  owner chooses among a game's sources is kept in a slot of its own, `ImageSlots`; a game's wide image,
  `ImageKinds.Hero`, is found and kept by the same service, a store's library hero first, then IGDB's
  artwork, its own slot only, its place asked of the store with the cover's), and what IGDB says
  of each game, whose cover a game shows when its store has none (`GameDataService`, and `GameDataScheduler` in `.Api`: a few games a turn, kept once for the
  instance, a store game pointing to its IGDB game and never merged for it), and the tags the stores' players
  gave each game, named in English whatever the language of the front (`StoreTagService`, and `StoreTagScheduler` in
  `.Api`: a few games a turn, kept once for the instance, by store entry; whether the game runs on SteamOS
  comes in the same answer and is kept with them), what an owner says of a game, by catalogue
  game and not by store entry (a status set by hand, whether it has no end, whether it is a favourite, and its last "not finished" with the
  time played then: `GameStanding`; while none is set, a game of the library is playing or paused from its
  sessions, worked out at each read by `StatusFromPlay` and never kept; the games that may be finished are
  worked out at each read too, by `MaybeFinished`; and so are the games to play next, scored against a taste
  drawn from the whole library by `NextGames`, nothing kept of them but the games set aside), and what is read
  back of it all: one game as an owner sees it (`GameService`), and the time played by year, by month of a game and by game of a month, counted by one
  rule (`PlaytimeService`), in the owner's time zone (theirs once set, UTC until then: the day of each gain is written
  in it, and written again when it changes); and its connectors, one
  project per outside source behind a port of the core (`Respawn.Games.Steam`: the Steam Web API, and
  with no key Steam's store (the covers' places, the players' tags) and its image host; `Respawn.Games.Igdb`: IGDB, with the token Twitch gives the
  instance, optional), tested
  against recorded answers under `Recorded/`, never against the source.
  One test project per module (`Modules/<Name>/Respawn.<Name>.Tests`), `Respawn.Tests` for the host and the
  architecture rules, `Respawn.Testing` for what they share; they start the real app against a real PostgreSQL.
- **Architecture is checked.** A module never references another module, its infrastructure or its tables, but
  through the contract that module made for it, from its core (`Respawn.Accounts.Contracts`: who shares what with a viewer); an inbound
  adapter never references its module's infrastructure; a core references no framework; a connector references
  its module's core only; each module owns one
  PostgreSQL schema and its migrations; no empty project. `ArchitectureTests` fails otherwise; CONTRIBUTING.md
  says how to add a module.
- **The public API is a contract.** Routes live under `/api/v1`; a breaking change means a new version. The front
  uses only these routes. Errors are always `{"error": {"code", "message"}}`. Each refusal is an `ApiError` declared once, as a static
  field of the module or the host that answers it (`GamesErrors`, `AccountErrors`, `HostErrors`), never made where
  it is answered: `ErrorCodeTests` checks the README's table of codes against those fields, and sees nothing else.
  `http_error`'s statuses (`HostErrors.HttpErrors`) are a list kept by hand of what the framework answers. A body
  that does not parse, or a value of it that a rule refuses, is a 422 `invalid_request`; 400 is the framework's, for
  a request it could not read (`invalid_key` and `unknown_time_zone`, older than the rule, stay 400 in v1). A route asks for a session unless it is
  marked `[AllowAnonymous]` and listed as open in `ContractTests`.
- **Runtime rules.** The app starts and `/healthz` answers with no database and no secret; `/readyz` answers
  once the database is connected to and migrated, which runs in the background and never holds a request (one
  that comes during the migration is a 503 `database_unavailable` with `Retry-After`, which the front follows),
  and while the database still answers; nothing is written
  outside `/tmp` and the data directory when one is given (`RESPAWN_DATA_DIR`); logs go to stdout. Keep it that way: the image is tested like this in CI. What runs in the
  background (the sync's schedule, the database's attempts) never stops the app, and says a trouble that lasts once, not at every turn.
- **Sign-in code.** Accounts, password checks and lockout go through ASP.NET Core Identity; cryptography comes
  from libraries (libsodium through Sodium.Core for Argon2id and for sealing the store keys users give,
  ASP.NET Core's OpenID Connect handler for a sign-in through a provider, which the API runs itself); never write
  a hash or a signature check by hand. A request header such as `Remote-User` never identifies anyone.
  "Sign in through Steam" links a library and never opens a session; its exchange is a library's too
  (AspNet.Security.OpenId.Steam), and what it proves is still checked to be a SteamID.
  Whatever takes a way of signing in away from an account or replaces it (a new password; a provider unlinked,
  when it comes) closes the account's other sessions with `ISessionStore.CloseOthersAsync` and revokes its API
  tokens with `IApiTokenStore.DeleteAllAsync`, as "sign out everywhere else" does; adding one (a provider linked)
  closes nothing.
- **Warnings are errors** in a Release build, and `dotnet format --verify-no-changes` is a required check.
- **Front.** `frontend/`, Angular 22 with signals and no Zone.js, Tailwind 4, Transloco, Vitest, in packages
  under `packages/`: `app` (the shell, its screens in `pages/`, the display settings in `settings/`), `ui` (the tokens and the base components),
  `data` (the API: its types, its client, each feature's queries). A package imports another through its `@respawn/x` barrel only, and only
  the ones `eslint.config.js` lists for it; `@x/...` is a package's own inside.
- **Angular as it is today.** Zoneless and OnPush are the defaults since Angular 21 and 22: neither is written
  out, and `ChangeDetectionStrategy.Eager` is refused by lint. State is signals (`signal`, `computed`,
  `input()`, `model()`), a singleton is a `@Service()`, dependencies come from `inject()`, host bindings go in
  `host`. Tests use Vitest's globals and wait with `await fixture.whenStable()` rather than forcing
  `detectChanges()`. Check angular.dev before reaching for an older idiom.
- **A screen and the focus.** A route's `title` is the translation key of the screen's name: `ScreenTitle`, the
  router's title strategy, writes the document's title from it in the language shown; a screen never writes it
  (a screen whose name depends on what it shows, a game's page or the sign-in, only lends it, with `named()`). Once another screen is shown, the root puts the focus on
  its `main` with `focusScreen`, which makes it focusable for that moment only: a `main` left focusable would
  take the focus of every click on plain text, and close the menus open in it. A control that leaves when pressed hands the focus to what takes its place; a button that
  waits after a press is `aria-disabled="true"` with a guard in its handler, never `disabled`, which drops the
  focus to the page.
- **Smart and dumb components.** A screen (`pages/x/x.ts`) or the shell is where the API, the router and the
  settings are injected; what it draws is made of components that only take inputs and emit outputs
  (`pages/x/components/`, `components/` when shared, `packages/ui` when it knows nothing of the app). A
  component of `ui` holds no sentence: its words are inputs.
- **Server state.** What the API answered lives in TanStack Query (`@tanstack/angular-query`, pinned to an exact
  version), not in a store or a service's signals. A feature's queries and mutations are the methods of a
  `@Service()` in `packages/data`, in `<feature>.queries.ts`; a component passes them to `injectQuery` or
  `injectMutation`, a guard to the `QueryClient`. A refusal is an `ApiFailure`, and a screen picks its sentence
  from the failure's `code`.
- **Forms** are signal forms (`@angular/forms/signals`); a field is `rs-text-field` bound with `[formField]`.
- **Where a look is written.** A base component of `packages/ui` carries its look in its own stylesheet
  (`x.css` beside `x.ts`, `styleUrl`), written as CSS on the `--rs-*` tokens inside `@layer components`: a
  variant or a state is a selector (`:host([data-variant='primary'])`, `[aria-pressed='true']`), never a table
  of class strings in the `.ts`. Like every component, its template is in `x.html` as soon as it is more than a slot or a value.
  Tailwind utilities are for the layout of a screen, in its template.
- **Content security policy.** `default-src 'self'`, and for the document alone the style elements that carry
  the nonce of the response: Angular brings component styles that way, and the host writes the document with
  a new nonce each time. So no inline script, no `style` attribute written in a template, and no style
  element made by hand. `[style.x]` bindings are fine. `/docs`, the page of the API's description, has a
  policy of its own (`data:` images, no nonce); do not widen the app's for a library.
- **Design tokens.** Every token is a `--rs-*` custom property in `packages/ui/src/styles/tokens.css`, switched
  at run time by `data-theme` and `data-character` on the root element. Components use the semantic Tailwind
  names mapped in `theme.css` (`bg-surface`, `rounded-card`, `type-body`), never a hex value; the default
  palette is removed, so a palette step produces no style. One layout breakpoint: `wide:`; the header alone has a second one, `roomy:`, from which the search is a field. What only a computer can do (launch a game in its Steam client) is hidden by `touch-only:`, a device whose only pointer is a finger, never by a width.
- **No text in a template.** Every sentence is a key of `i18n/fr.json` and `i18n/en.json`, which keep the same
  keys (the foundations page, absent from the production build, has its own pair beside it); lint refuses a literal text node, and a literal in an attribute that is read or heard (`aria-label`,
  `placeholder`, `title`, `alt`...). A language is shown and remembered only once its translations loaded.
- **API types are generated.** `frontend/openapi.json` is the description the API serves and `api-types/types.gen.ts`
  comes from it (`npm run gen:api`); the CI fails when either is stale. Never edit them by hand.
- **End-to-end.** `e2e/`, Playwright against the image on an empty instance (`e2e/compose.yml`), whose outside
  sources are answered from memory (`e2e/sources.mjs`: add there what a new screen needs of them), its tests in
  order, each going on from the one before. A test there finds an element as a person does: by its role and
  name, or by the `data-*` attribute the template already gives it. A step taken by more than one test
  (a browser of its own, signing in, making an invitation, linking the library, the test provider's page) is a helper of
  `e2e/support/`, by subject. Running it: CONTRIBUTING.md.
- **Checks and dependencies**: CONTRIBUTING.md. When the `node` and `sdk` services of the compose file are up,
  run the checks in them (`docker compose exec`) rather than in a new container. They check the checkout that
  started them: `docker compose ps`, run from where you work, must list them. From another worktree, use a
  new container, never the first checkout's services.

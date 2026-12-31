# Contributing

The checks the CI runs, locally. They need Docker only: the tools run in the .NET SDK image of the Dockerfile,
against the database server of `docker-compose.yml`. With the .NET 11 SDK installed, the same `dotnet` commands
run directly (the tests then reach the database on `localhost`, their default).

A pull request comes from a branch of this repository. One from a fork cannot pass the required checks: its
token is read-only, and `conventions / lint` and `image / build` send their findings to code scanning.

```bash
docker compose up -d db
# The network is named after the checkout's directory: <directory>_default.
docker run --rm --network respawn_default -v "$PWD:/work" -w /work \
  -e RESPAWN_TEST_DATABASE_URL=postgresql://respawn:respawn@db:5432/respawn_test \
  -e TESTINGPLATFORM_TELEMETRY_OPTOUT=1 \
  mcr.microsoft.com/dotnet/sdk:11.0 sh -c '
    dotnet restore Respawn.slnx --locked-mode &&
    dotnet format Respawn.slnx --verify-no-changes --no-restore &&
    dotnet build Respawn.slnx --no-restore --configuration Release &&
    dotnet test --solution Respawn.slnx --no-build --configuration Release -- --minimum-expected-tests 1'
docker build -t respawn .
```

The tests run on Microsoft Testing Platform (`global.json`): `dotnet test` takes the solution with `--solution`
and hands the options it does not know to xUnit.net, so `--filter-class Respawn.Tests.ContractTests` runs one
class. A failing test prints its message and stack, and `dotnet test` exits with code 2.
`TESTINGPLATFORM_TELEMETRY_OPTOUT=1` turns off the platform's telemetry: it is set above, in the CI and in the
compose file's `sdk` service; set it too for a `dotnet test` run on the machine. The CI and the command above
pass `-- --minimum-expected-tests 1`, so a test program that runs no test fails; a run with `--filter-class` goes
without it, since the programs without that class run none.

Each test class runs in a database of its own, beside the `respawn` database the compose app uses: the
classes run side by side, the tests of one class one after the other, and each test empties its tables
(`[assembly: DatabasePerClass]` in each test project). `RESPAWN_TEST_DATABASE_URL` gives the server and a base
name ending in `_test` (anything else is refused); a class puts its project's name and its own in it, so
`respawn_test` gives `respawn_accounts_groups_test` for `GroupsTests` in `Respawn.Accounts.Tests`, and
`respawn_host_contract_test` for `ContractTests` in the host's tests. The tests create these databases when they are missing (and
four more, also ending in `_test`: two for the connection tests, with a role, and one for each test of an
upgrade, of the accounts and of the games), so the account needs the right to create databases and roles. No test drops a
database: dropping one makes the server write everything to disk first, which takes seconds while the
classes create theirs; a test that needs a database as new takes `TestDatabase.Fresh`, which empties it.
A name is at most 63 characters, what PostgreSQL keeps; a longer one is refused. The role the connection
tests use stays too, unable to sign in between two runs.

So the databases of a renamed or removed class stay on the compose server. To drop every test database,
with no test running (the compose app's `respawn` database is kept):

```bash
echo "SELECT format('DROP DATABASE %I', datname) FROM pg_database WHERE datname LIKE '%\_test' \gexec" |
  docker compose exec -T db psql -U respawn -d postgres
```

## The tools, kept running

The commands above and below start from an empty container each time, so each one installs the packages again
before it checks anything. `docker-compose.yml` also has the two tools as services that stay up, `sdk` and
`node` (profile `tools`): the packages stay installed and the build stays warm between two checks. They mount
the sources, `sdk` reaches the database by its name and already has `RESPAWN_TEST_DATABASE_URL`.

```bash
docker compose --profile tools up -d node sdk   # once; the database comes with sdk
docker compose exec sdk dotnet test --solution Respawn.slnx
docker compose exec node npm ci                 # once, then after a change to package-lock.json
docker compose exec node npm test
```

Any command of this page runs the same way, without its `docker run` and without `npm ci`. The dev server too,
on http://localhost:4200, with the app beside it (`docker compose up -d --build app`); `--poll` because a
change made on Windows or macOS does not reach a watcher inside the container:

```bash
docker compose exec node npm start -- --host 0.0.0.0 --poll 2000
```

`docker compose --profile tools down` stops them with the rest.

What to know before leaning on them:

- **They check the checkout that started them.** The services mount the directory `docker compose up` ran in,
  and the compose project is named after it. From another checkout or worktree, `docker compose exec` finds no
  service, and reaching the first one's (`-p`) would check its sources, not yours. A second checkout cannot
  start its own beside the first either: ports 5432 and 4200 are already published.
- **One set of tools per checkout.** What `sdk` builds lands in the sources: `bin/` and `obj/` hold the
  container's paths. An editor reads them fine; `dotnet` run on the machine itself against the same checkout
  would break on them, or rebuild them and break the service in turn. Pick one side; to change, delete `bin/`
  and `obj/`. The `node` service writes the front's build cache and output there too (`frontend/.angular`,
  `frontend/dist`).
- **The front's packages are a volume of the `node` service**, not the checkout's `node_modules` (reading them
  through a disk shared from Windows or macOS is slow): an editor on the machine needs its own `npm ci`. The
  volume starts empty, and `npm ci` in the service empties it before it fills it. The checkout's folder is
  still the one the `docker run` commands of this page fill, with Linux binaries: after one of them, or on a
  checkout whose service filled that folder before it had a volume, `npm ci` on the machine again.
- **Port 4200 is the `node` service's** as long as it is up, dev server running or not: the dev server run
  apart (next section), or one started on the machine, then finds the port taken.
- **On a Linux host, what they write belongs to root** (as with the `docker run` commands): removing `bin/` or
  `obj/` then takes `sudo`, or an `rm` through the service. So does the folder the volume is laid over: on a
  new checkout, `mkdir frontend/node_modules` before the first `up`, or Docker makes it, as root, and `npm ci`
  on the machine is refused.

## The front

The front's checks, in the Node image of the version `frontend/.nvmrc` names (the one the CI and the image
use), or with that Node installed the same `npm` commands in `frontend/`:

```bash
docker run --rm -v "$PWD/frontend:/web" -w /web "node:$(cat frontend/.nvmrc)-slim" sh -c '
  npm ci &&
  npm run format:check &&
  npm run lint &&
  npm run build &&
  npm test'
```

The dev server, on http://localhost:4200. It hands `/api` and `/healthz` to the app, started beside it
(`docker compose up -d --build app`, on port 8080); `RESPAWN_API` says where that is when the dev server runs
in a container. It runs in the `node` service, on the compose network where the app answers by its name: with
the service up, as above; without it, in a container of that service that stops with the dev server:

```bash
docker compose --profile tools run --rm --service-ports node sh -c 'npm ci && npm start -- --host 0.0.0.0 --poll 2000'
```

The app itself serves the front only in the image, which builds it: `docker compose up --build` is the way to
see the two together. Run from the sources, the app has no front and its addresses answer 404; the API works.

The API's types are generated: `frontend/openapi.json` is a copy of what the API serves, and
`packages/data/src/lib/models/api-types/types.gen.ts` is what `@hey-api/openapi-ts` makes of it. After a change to a
route or to a body, with the app running (`docker compose up --build`), save the description again and
regenerate; the CI compares both and fails when one is stale.

```bash
curl -fsS http://localhost:8080/api/v1/openapi.json -o frontend/openapi.json
docker run --rm -v "$PWD/frontend:/web" -w /web "node:$(cat frontend/.nvmrc)-slim" sh -c 'npm ci && npm run gen:api'
```

[frontend/README.md](frontend/README.md) describes the design tokens, the fonts and the translations.

## The end-to-end suite

`e2e/` drives a browser through the app as a person would: Playwright against the image, on an instance
that starts empty. Its projects run in order, each after the one before (`e2e/playwright.config.ts`):

- `setup`: the first account, made at `/sign-in`, the administrator, whose session the others start from;
- `invitations`: an invitation made (its QR code read, its link copied) and opened, the guest's account and
  tabs, sharing, a used or taken back link, the home's question once someone joined;
- `accounts`: signing in and out, registration opened and closed, the other sessions closed, the keyboard
  alone, the time zone, the theme and the language kept;
- `phone`: on a phone's screen, a Steam library linked and read from the test sources, then each screen fits
  the narrowest width (320 px) with that library in it, a game's page included, and is drawn with nothing its
  content security policy blocks, the navigation, an invitation made;
- `providers`: signing in through a provider: refused with registration closed, let in by an invitation,
  signing in again, a provider linked to an existing account and then signed in with.

Their tests go on from one another and need the instance empty at the start, so they are never retried.
The steps they share are helpers in `e2e/support/`, one file per subject (browsers, the people the tests make,
accounts, invitations, the library, the provider, the QR code), imported from `../support`. Playwright runs their TypeScript without checking
its types: `npm run typecheck` does, with the front's strictness (`e2e/tsconfig.json`), before the tests.

`e2e/compose.yml` starts the image as the CI's image test runs it (its own user, a read-only root filesystem,
no secret), a PostgreSQL kept in memory, a test OpenID Connect provider, and the tests in Playwright's image,
which reach the app on `localhost:8080`. The provider ([mock-oauth2-server](https://github.com/navikt/mock-oauth2-server),
"Mock provider" on the sign-in page) signs in whoever is typed on its page. An issuer must be an `https`
address, so `e2e/certs.sh` makes a certificate authority for the run, signs the provider's certificate for
`https://oidc:8443` with it and throws its key away; the app trusts it through `SSL_CERT_FILE`, and the
browser of the `providers` project accepts it. The outside sources (Steam's API, store, images and sign-in,
Twitch, IGDB) are one more container, `sources`, answering under their own names from `e2e/sources.mjs` with a
certificate of the same authority: a few invented games, in the shape of the real answers. Nothing leaves the
network, and the keys the app is given are nobody's. What follows a reading comes within the run because a
reading made on request wakes its schedules, and the wishlist they read wakes the prices'. It is a compose project of its own (`respawn-e2e`) and publishes no port, so it runs beside
the development one. Docker is all it needs:

```bash
docker compose -f e2e/compose.yml down -v
docker compose -f e2e/compose.yml run --build --rm tests
```

`--build` builds the image from this checkout; without it, the last one tagged `respawn:e2e` is tested.
`run` starts what the tests need and gives their exit code (`up --exit-code-from` would stop everything as
soon as the certificate's container ends).
`down -v` first: `run` leaves the app and its database up, and the suite needs an empty instance (it says so
when it is not). Arguments after `tests` replace its command: `run --rm tests sh run-tests.sh --project
invitations` gives them to Playwright (a project runs with the ones it depends on). What the run writes in
`e2e/` is given back to the owner of the checkout, so a Linux host deletes it without root. The report of a failed run is in `e2e/playwright-report/` and
its traces in `e2e/test-results/` (`npx playwright show-trace`, or [trace.playwright.dev](https://trace.playwright.dev)).
The accounts it makes use `example.org` addresses and passwords drawn at each run, kept nowhere.

The CI runs it in a job of its own, against an image built from the same Dockerfile, and publishes no image
that failed it. Its files are formatted with the front's Prettier
(`npx prettier --write --ignore-path ../e2e/.prettierignore ../e2e` from `frontend/`, which would otherwise
read its own ignore files and reformat the reports). `@playwright/test` in `e2e/package.json` and Playwright's image in `e2e/compose.yml` are the same
version: the image carries the browsers that version drives, and Renovate moves both in one PR.

## Layout

The app is split by responsibility, not by layer. Each module under `backend/Modules/` is hexagonal: a core,
and adapters around it.

| Project | Holds | May reference |
| --- | --- | --- |
| `Respawn.Host` | composition only: `Program.cs`, the HTTP pipeline, one `Add<Module>()` per module, the front's files | everything, but no database driver; nothing references it but the tests |
| `Respawn.Persistence` | the database connection: opened, and every module's schema migrated, in the background from the start; a rotated password followed | the shared kernel; no module |
| `Respawn.SharedKernel` | what modules and the host agree on: the error format, the database contracts, what a navigation may come back to (a path of the app, never another site), and a query's closed list of words | nothing, not even a package |
| `Modules/Accounts/Respawn.Accounts` | the core: use cases and the ports they need | nothing; no package |
| `Modules/Accounts/Respawn.Accounts.Infrastructure` | outbound adapters: EF Core, ASP.NET Core Identity, sessions, and the module's contract implemented | its core, its contract, the shared kernel |
| `Modules/Accounts/Respawn.Accounts.Contracts` | what another module may ask of Accounts: who shares what with a viewer (`IShares`) | nothing; no package |
| `Modules/Accounts/Respawn.Accounts.Api` | inbound adapter: the controllers of `/api/v1`, the session cookie, the sign-in through a provider (ASP.NET Core's OpenID Connect handler) | its core, the shared kernel |
| `Modules/Accounts/Respawn.Accounts.Tests` | the tests of the module, which start the real app in-process | its module, the test support |
| `Modules/Games/Respawn.Games` | the core: the catalogue, the libraries, the sync and what each game gained by each reading, the import of a store's yearly reviews, the covers and each account's choice among them, what IGDB says of each game, the tags the stores' players gave each game, what each account says of a game (its status, a game with no end, a favourite, a game set aside), the statuses followed from the sessions, the games that may be finished and the games to play next, what is read back of them (one game as its owner sees it, the time played by day, by year, by month and by game), and the ports they need | nothing; no package |
| `Modules/Games/Respawn.Games.Infrastructure` | outbound adapters: EF Core, the encryption of the store keys users give (libsodium), and the files of the kept covers in the data directory | its core, the shared kernel |
| `Modules/Games/Respawn.Games.Steam` | a connector: the Steam Web API behind the core's `ILibrarySource` and `IYearReviewSource`, and Steam's store and image host, asked with no key, behind `ICoverSource` and `IStoreTagSource` (the tags its players gave each game, and their names in English; whether each game runs on SteamOS) | its core only |
| `Modules/Games/Respawn.Games.Igdb` | a connector: IGDB, with the token Twitch gives the instance, behind the core's `IGameDataSource` (which IGDB games the games of a store are, and what IGDB says of those: genres, themes, summary, cover, release day, similar games, durations), and IGDB's image host, asked with no token, for the covers | its core only |
| `Modules/Games/Respawn.Games.Api` | inbound adapter: the controllers of `/api/v1`, the schedules of the sync, of the import of the yearly reviews, of the covers' places, of what IGDB says of the games, of the stores' tags, of the instance's old answers and of the encryption key while it is changed (seven timers in the app's process), and "Sign in through Steam", whose exchange with Steam (the browser sent there, its answer checked with it) is a library's | its core, the shared kernel |
| `Modules/Games/Respawn.Games.Tests` | the tests of the module, which start the real app in-process | its module, the test support |
| `Respawn.Tests` | the tests of the host and of the solution as a whole: the runtime contract, the database connection, the architecture rules | everything |
| `Respawn.Testing` | what every test project shares: the app started in-process, the test database; not a test project | the host |

The rules, checked by `ArchitectureTests`:

- A module never references another module's core, infrastructure or tables, only the contract that module
  made for it (`Respawn.Accounts.Contracts`), from its core; the contract references nothing and brings no
  package, and the module that made it implements it in its infrastructure. No table points into another
  schema: another module's row is known by its id (an account, in `Games`).
- A core references no framework and none of its adapters: no ASP.NET Core, EF Core, `Microsoft.Extensions`,
  IdentityModel, Npgsql or Sodium, and no other project of the app.
- An inbound adapter never references its module's infrastructure: the host puts them together.
- Each module owns one PostgreSQL schema, one `DbContext` and its migrations (`accounts` for Accounts, `games`
  for Games).
- The host holds no database driver: the connection is `Respawn.Persistence`'s, which knows no module.
- No empty project: a module or a layer is created when it has something to hold. And every project of
  the solution is one the rules know.
- A connector to an outside source is a project of its own in its module (`Respawn.<Module>.<Source>`). It
  references the module's core and nothing else of the app: not the database, not the shared kernel, not
  another connector.

A new module adds its three projects and its test project under `backend/Modules/<Name>/`, an `Add<Name>()`
in `Respawn.Host/Modules/`, and its assemblies and its schema to `ArchitectureTests`; `Respawn.Testing`
empties every table of its schema before each test. A module's tests live in the module;
what only they need (a fake of an outside service) stays there, not in `Respawn.Testing`. A port belongs to the module that uses it;
an adapter that lives in its own project (a connector to an outside source) only references that module's core.
A use case of a core is exposed through an interface of its `Ports/` (`IAccountService`, `IGameService`), even
with a single implementation: the inbound adapters know the core by its ports only, never by its services.

A connector is tested against recorded answers, never against its source: the answers are files under
`Recorded/` in the module's tests, in the source's own shape and made anonymous (nobody's library, account
or key), and a fake of the source plays them back in memory. A secret a connector needs is read each time it
is needed and never at start, from the environment or a file under `/secrets`, sent in a header rather than in an address
when the source allows it, and never written in a log or in an error. What a source gives to anyone is
asked through a client of its own, which never carries the secret. What a source says is never put in an
address as it is: an id or a path is checked for its shape first, and the host is the connector's.

## Dependencies

Versions are in each `.csproj`; the resolved graph is in the `packages.lock.json` beside it, and the CI and
the image restore in locked mode. After changing a version, write the lock files again:

```bash
dotnet restore Respawn.slnx --force-evaluate
```

Renovate keeps both current. The front's versions are in `frontend/package.json` and its resolved graph in
`frontend/package-lock.json`, which `npm ci` installs exactly.

## Database changes

A change to a module's entities or to its `DbContext` needs a migration in that module, generated by the EF
Core tools (here for Accounts):

```bash
dotnet tool install --global dotnet-ef
dotnet ef migrations add <Name> --project backend/Modules/Accounts/Respawn.Accounts.Infrastructure \
  --startup-project backend/Modules/Accounts/Respawn.Accounts.Infrastructure -o Persistence/Migrations
```

Migrations run as the app starts, in the background, so they must be safe on a database that already holds
data, and be stopped part way when the app stops (each runs in a transaction); requests are answered 503 with
`Retry-After` while one runs. The
generated files are left as the tools write them: `.editorconfig` marks the folder as generated code.
Some tables are derived from others: `games.playtime_gains` is written from `games.observations` with each
reading, so a migration that changes observations writes the gains of the accounts it touches again.

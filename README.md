<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/logo-dark.svg">
  <img src="docs/logo-light.svg" alt="" width="72" height="72">
</picture>

# respawn

[![CI](https://github.com/thomas-lg-lab/respawn/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/thomas-lg-lab/respawn/actions/workflows/ci.yml)
[![OpenSSF Scorecard](https://api.scorecard.dev/projects/github.com/thomas-lg-lab/respawn/badge)](https://scorecard.dev/viewer/?uri=github.com/thomas-lg-lab/respawn)
[![License: AGPL-3.0-or-later](https://img.shields.io/badge/license-AGPL--3.0--or--later-blue)](LICENSE)
[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4)](global.json)
[![PostgreSQL 19](https://img.shields.io/badge/PostgreSQL-19-4169E1)](docker-compose.yml)
[![Angular 22](https://img.shields.io/badge/Angular-22-DD0031)](frontend/package.json)
[![Tailwind CSS 4](https://img.shields.io/badge/Tailwind%20CSS-4-06B6D4)](frontend/package.json)
[![Conventional Commits](https://img.shields.io/badge/Conventional%20Commits-1.0.0-FE5196)](https://www.conventionalcommits.org)

Self-hosted game library: stats, backlog and next-game suggestions.

Link a Steam account and respawn reads its library every day: what you own, how long you played each game,
and, from one day's reading to the next, what you played and when. The home tells you what to pick up again
and where your time went.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/home-dark.webp">
  <img src="docs/screenshots/home-light.webp" alt="The home: the game to resume, the games played lately, three figures, the time played per year and the most played games">
</picture>

<table>
  <tr>
    <td width="50%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/library-dark.webp">
        <img src="docs/screenshots/library-light.webp" alt="The library as covers, each with its title and its playtime, and the choice of covers or a list beside the sort">
      </picture>
    </td>
    <td width="50%">
      <picture>
        <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/time-dark.webp">
        <img src="docs/screenshots/time-light.webp" alt="The Time tab: the most played games as tiles as large as their playtime, coloured by their last session">
      </picture>
    </td>
  </tr>
  <tr>
    <td align="center"><b>The library</b>: covers or a list; search, filter, sort</td>
    <td align="center"><b>The time map</b>: where the hours went</td>
  </tr>
</table>

<sub>A demo library: real titles, made-up playtime.</sub>

**Status: early days.** What works today:

- **Your Steam library, read every day** by the app itself, with the instance's Steam Web API key or one you
  give (kept encrypted, never shown). Each reading is kept, and the history is built from them: no game is
  ever taken out behind your back, one the store stops listing is only flagged. The years before the first
  reading come from Steam's Year in Review, from 2022 on.
- **The home**: the game to resume, with "Launch in Steam", the ones played lately, your playtime, the last
  two weeks and the games never launched, the time played per year, the most played and their time map,
  what is left to play in hours (the games never launched, at IGDB's normal pace, by length; a game with
  no duration, or one said to take more than 200 hours, counted apart), three never launched drawn at
  random, the games your time says you may have finished, and the latest days played; each figure, each
  length and the ranking open the library on the games they count.
- **Statuses**, each account its own: to play, playing, paused, finished or dropped, set on a game's page
  or, while none is set, playing and paused followed from your sessions; a mark for the games that never
  end, and a favourite, the games you loved. The games whose time reached their usual length come one card at a time, to say finished, not yet
  or never ending with a swipe, a button or a key; "not yet" keeps a game away until it is played half as
  long again.
- **What to play next**, each proposal explained: the games never launched, set to play or left paused,
  scored against a taste drawn from your hours, your statuses and your favourites, each with the games
  you played it is like and what weighs most in its score. One on the home with the others under it, all
  of them on their own page by the time you have (an evening, a few weeks, a game to resume); a game you
  don't want now is set aside for 30 days, and can be put back at any time. Above them, **what you feel
  like playing**, in your own words, French or English ("something short and cosy", "un souls-like en
  coop"): the games left to play that answer it, those your taste would not propose included, and what was
  understood of it said back. A first try, with no outside service: the words are matched against your
  library's tags, genres and themes and a list of everyday words for them and for a length.
- **The library** as covers or as a list, each browser keeping its own choice, searched, filtered (launched,
  recent, never launched), narrowed by genre, theme, Steam's tags, length and status (the tags Steam's players gave,
  in English, as IGDB's genres and themes are: "Souls-like", "Local Co-Op"; several genres, themes or tags keep the games that have
  them all, several lengths any of them; a game's page leads there with one of its genres) and
  sorted, all of it kept on its address; **the Time tab**, the time
  map in full.
- **Covers** wherever a game is shown: Steam's, IGDB's where Steam has none, and for each account the one
  it chose on the game's page when a game has both; asked of their source once and kept by the instance when
  it has a data directory, and asked for only as they come near the screen. Across the top of a game's
  page and behind the game to resume on the home, its wide image: Steam's library hero, IGDB's artwork
  where Steam has none, kept the same way.
- **The page of a game**, reached from wherever a game is shown and from the search: its time, its rank, this
  year and the last two weeks, its months since 2022 as a calendar, and for a month the other games played
  then; what IGDB says of it (its genres and themes, what it is about, in English, the month it came out) and
  how long players say it takes, rushing, normally and at 100 %, set against your own time; the games of your
  library IGDB lists as close to it; its pages on Steam and IGDB, "Launch
  in Steam" on a computer, and taking a game Steam no longer lists out of the library.
- **Accounts**: local accounts (the first one is the administrator), or sign-in through any OpenID Connect
  provider; the language (French or English), the theme and the character of the labels kept on the
  account; the account screen with its linked Steam accounts, a reading on request, your own key and
  unlinking.
- **Sharing with the group**, each part chosen apart and private until shared: your library and its time,
  your opinions (statuses, favourites, the games that never end), your activity (when you played). The
  Members tab lists who shares with you, and a member's library shows only the parts they share.
- **A versioned public API** under `/api/v1` with its OpenAPI description, which the front uses and nothing
  else; a script or another app reads it with a token of its account, made on the account screen, which reads
  and never writes.
- On a phone as on a desktop, in light or dark.

**Roadmap**, in order:

1. **Now**: **the wishlist and whether to buy.** The Wishlist page weighs each wished game against the library's
   taste, with its price per country, whether it runs on SteamOS, and the games already owned that are close to
   it and were never launched; next, IsThereAnyDeal as an optional source (the lowest ever, the subscriptions
   that include a game) once it gives out keys again.
2. **Later**: **more stores.**

What changed: the notes of each [release](https://github.com/thomas-lg-lab/respawn/releases) say what it brought,
and the [commits on `main`](https://github.com/thomas-lg-lab/respawn/commits/main), one per pull request, what
came since the last one.

Contents: [Run it](#run-it) · [Configuration](#configuration) · [Behind a reverse proxy](#behind-a-reverse-proxy) ·
[Sign-in](#sign-in) · [API](#api) · [How it is built](#how-it-is-built) ·
[Images and releases](#images-and-releases) · [Development](#development) · [Security](#security) ·
[License](#license)

## Run it

With Docker, the app and its database:

```bash
docker compose up --build
```

Then open http://localhost:8080. The first account created becomes the administrator; registration is closed
after it, until the administrator opens it on the account screen.

That compose file is for trying the app on one machine, not for serving it: its database password is a
throwaway (`respawn`, in `POSTGRES_PASSWORD` and `RESPAWN_DATABASE_URL`), and `RESPAWN_COOKIE_SECURE: "false"`
sends the session cookie over plain HTTP, without the `Secure` flag or the `__Host-` prefix. Served over HTTPS,
behind a reverse proxy or not, give the database a password of its own and leave `RESPAWN_COOKIE_SECURE` unset.

The image alone, against a PostgreSQL database of yours:

```bash
docker run --rm -p 8080:8080 --read-only --tmpfs /tmp \
  -v respawn-data:/data -e RESPAWN_DATA_DIR=/data \
  -e RESPAWN_DATABASE_URL=postgresql://respawn:change-me@db.example.org:5432/respawn \
  ghcr.io/thomas-lg-lab/respawn:edge
```

What the app expects from where it runs:

| | |
| --- | --- |
| HTTP | port 8080, moved only with `ASPNETCORE_HTTP_PORTS`, the port the `HEALTHCHECK` asks (moved any other way, with `ASPNETCORE_URLS` or `--urls` for one, the probe still asks 8080 and the container shows unhealthy); `GET /healthz` answers `{"status": "ok"}` with no database and no secret, and the image's `HEALTHCHECK` asks it every 30 seconds (`docker ps` shows `healthy`); point a cluster's liveness probe at it. `GET /readyz` answers `{"status": "ready"}` once the database is connected to and its schemas migrated, and as long as it then answers a query within two seconds; 503 `database_unavailable` otherwise: point a readiness probe at it when another replica can take the traffic. With a single replica, keep its readiness on `/healthz`: a readiness on `/readyz` would take the whole app, the front included, out of the service while the database is migrated or away, instead of letting the app answer the 503 the front waits on |
| Database | PostgreSQL (tested on 19); the app creates and migrates its own schemas as it starts, in the background |
| Filesystem | read-only root filesystem; nothing is written outside `/tmp` and, when `RESPAWN_DATA_DIR` is set, that directory (the covers; `/data` in the image, owned by its user) |
| User | any non-root user (the image runs as 10001) |
| Logs | stdout |
| Secrets | the database connection string, the Steam Web API key, the encryption key and, optional, IGDB's client id and secret, each from the environment or a mounted file; none is needed to start |

## Configuration

Everything is read from the environment. Nothing is required to start.

| Variable | Default | Meaning |
| --- | --- | --- |
| `RESPAWN_DATABASE_URL` | none | PostgreSQL connection string: a URI (`postgresql://user:password@host:5432/database`) or Npgsql's `Host=...;Username=...` form |
| `RESPAWN_DATABASE_URL_FILE` | `/secrets/database-url` | File holding the connection string, read when the variable is not set; its password is read again for every new connection |
| `RESPAWN_DATA_DIR` | none | The directory where the instance keeps its files, today the games' covers: an absolute path the app can write to, on a volume. Set it: without it nothing is kept, and every cover is fetched from its source each time it is shown. The image has `/data` for it, and `docker-compose.yml` sets it. [The data directory](#the-data-directory) says how to set it and what goes there |
| `RESPAWN_PUBLIC_URL` | none | The address the instance is reached at: scheme, host, and port if any (`https://respawn.example.org`). Set it behind a reverse proxy: linking a Steam account and signing in through a provider send the browser to Steam or the provider, which send it back to this address. Without it, the address of the request is used |
| `RESPAWN_STEAM_API_KEY` | none | The instance's [Steam Web API key](https://steamcommunity.com/dev/apikey), which reads the libraries of the linked Steam accounts. A user may give their own key on their linked account, which is then the only one that reads it. Without either, no Steam library is read. A key that is not letters and digits is never sent: the start says it is malformed, and Steam is read as without one |
| `RESPAWN_STEAM_API_KEY_FILE` | `/secrets/steam-api-key` | File holding the key, read when the variable is not set, and read again at each reading |
| `RESPAWN_IGDB_CLIENT_ID`, `RESPAWN_IGDB_CLIENT_SECRET` | none | The client id and secret of a [Twitch application](https://dev.twitch.tv/console/apps), the instance's access to [IGDB](https://api-docs.igdb.com/), the database of games that brings a cover where Steam has none, the genres and themes, a summary, the day a game came out, how long it takes and the games close to it. Optional: without both, IGDB is never asked anything, and the start says so; it says too when either is malformed, not letters and digits, and IGDB is not asked then either |
| `RESPAWN_IGDB_CLIENT_ID_FILE`, `RESPAWN_IGDB_CLIENT_SECRET_FILE` | `/secrets/igdb-client-id`, `/secrets/igdb-client-secret` | Files holding them, read when the variables are not set, and read again each time IGDB is asked |
| `RESPAWN_IGDB_GAMES_PER_TURN` | `100` | The most games IGDB is asked about every five minutes: a library seen for the first time is spread over several turns |
| `RESPAWN_STORE_COUNTRY` | `US` | The country the wished games' prices are read in for the accounts that chose none, ISO 3166 two letters (`FR`): a store prices a game by country, in that country's currency. Two letters that are not a country stop the start |
| `RESPAWN_ENCRYPTION_KEY` | none | 32 random bytes in base64 (`openssl rand -base64 32`; a placeholder such as all zeros is refused), which encrypt the Steam Web API keys users give on their own linked accounts. Without it, nobody can give one. Lost, the keys already given can no longer be read: their syncs fail until each user gives their key again. To change it, give the old one as `RESPAWN_ENCRYPTION_KEY_PREVIOUS` |
| `RESPAWN_ENCRYPTION_KEY_FILE` | `/secrets/encryption-key` | File holding the encryption key, read when the variable is not set, and read again each time it is needed |
| `RESPAWN_ENCRYPTION_KEY_PREVIOUS` | none | The encryption key a new one replaces, while it is changed: a key a user gave is still read with it, and encrypted again with the new one when it is read, and every 15 minutes for all of them. Remove it once the log says it can be removed, after the first of those passes. A previous key that is not one is said in the log too |
| `RESPAWN_ENCRYPTION_KEY_PREVIOUS_FILE` | `/secrets/encryption-key-previous` | File holding the previous key, read when the variable is not set, and read again each time it is needed |
| `RESPAWN_COOKIE_SECURE` | `true` | Session cookie sent over HTTPS only, under the name `__Host-respawn_session`, which a browser takes from this host alone and not from a neighbouring subdomain (the cookies of a sign-in through a provider carry the same prefix); `false` for plain HTTP on localhost, where it is `respawn_session` |
| `RESPAWN_SESSION_DAYS` | `30` | Lifetime of a sign-in |
| `RESPAWN_PASSWORD_MIN_LENGTH` | `12` | Minimum length of a local password, 256 at most: a request carries no longer one |
| `RESPAWN_LOCKOUT_THRESHOLD`, `RESPAWN_LOCKOUT_MINUTES` | `5`, `15` | Failed sign-ins before an account is locked, and for how long |
| `RESPAWN_LOCAL_SIGN_IN` | `true` | Sign-in and registration with an e-mail and a password. `false` leaves the providers of `RESPAWN_OIDC_PROVIDERS` as the only way in: the app does not start without one. A session opened before stays, and its password can still be changed. The row `local_sign_in_enabled` of `accounts.settings`, which turned it off before, is no longer read: while it is there and this is `true`, the start logs a warning |
| `RESPAWN_AUTH_RATE_LIMIT` | `10/minute` | Requests per client on the sign-in routes, and apart on the returns from a sign-in provider, on the returns from Steam when an account is linked, and on the routes that give or take away a user's own Steam key (`second`, `minute` or `hour`). A client is an IPv4 address or an IPv6 /64; a request over the limit is answered 429 `too_many_requests` with `Retry-After`, the seconds left in the window, a return from a provider or from Steam goes back to the app instead |
| `RESPAWN_OIDC_PROVIDERS` | none | JSON list of `{"name", "issuer", "client_id"}`, with an optional `"label"` (what the sign-in page shows, 40 characters at most) and `"create_accounts": true` (someone the provider proves gets a member account even while registration is closed): OpenID Connect providers to sign in with, the instance being a public client of each (no secret). A name is lower case letters, digits and dashes (32 at most), once per list; an issuer is an `https` URL. Each provider sends the browser back to `<public address>/api/v1/auth/oidc/<name>/callback`, the address to register with it |
| `RESPAWN_TRUSTED_PROXIES` | `127.0.0.1,::1` | Comma-separated addresses or networks (`192.0.2.10`, `198.51.100.0/24`) of the reverse proxies whose `X-Forwarded-For` is trusted. Set it behind a reverse proxy |
| `AllowedHosts` | `*` | Semicolon-separated host names the app answers (`respawn.example.org`, `*.example.org`); a request for another gets a 400. ASP.NET Core's own setting, under its own name. The image's `HEALTHCHECK` asks for the first one, so it stays `healthy` |

Numbers are whole numbers from 1 to 1,000,000 (`RESPAWN_PASSWORD_MIN_LENGTH` to 256). `RESPAWN_COOKIE_SECURE` and `RESPAWN_LOCAL_SIGN_IN` are `true` or `false`
(`1`, `yes`, `on` and `0`, `no`, `off` are read too). A value that cannot be read is refused by name, not replaced by its default: the app does not start, and its log says which.

A URI connection string accepts the options `sslmode`, `sslrootcert`, `connect_timeout` and `application_name`;
any other is refused, so a typo is not silently ignored. Without `connect_timeout`, a connection attempt is given
up after five seconds.

### The data directory

`RESPAWN_DATA_DIR` is the only place, besides `/tmp`, where the app writes. Today it holds the covers and the
wide images across the top of the games' pages: each one is fetched from its source (Steam, or IGDB) the first time it is shown, written there, and served from
that file afterwards. The library then loads its covers from the instance itself, and a cover is still shown
when its source does not answer or no longer has it.

How to set it:

- **With the image**: mount a volume on `/data` and set `RESPAWN_DATA_DIR=/data`, as in
  [Run it](#run-it) and in `docker-compose.yml`. `/data` belongs to the image's user (10001), so a named
  volume can be written as it is.
- **With a folder of the host** (a bind mount): make it writable by the user the container runs as
  (`chown 10001:10001 <folder>` for the image's default user).
- **From the sources**: any absolute path the app's user can write to.

What the app does with it:

- **At start**, it creates `images/` there and writes and removes a file to be sure it can. A path that is
  not absolute, or a directory it cannot write to, stops the start, and the log says why. The log then says
  once whether covers are kept, and where.
- **The files** are `images/cover/<source>/<key>.<jpg|png|webp>` (`steam`, `igdb`), one per cover, and
  `images/hero/<source>/<key>.<jpg|png|webp>` for the wide images, one per game whose page was opened (Steam's
  are 1920 x 620, some 270 KB each and under 1 MB, so about 300 MB if the pages of a thousand games are
  opened; IGDB's 1920 x 1080); a cover
  chosen from another source and the game's own share one file when they are one image. Each is written in
  `images/tmp` and then moved into place, so a stop never leaves half a file; what is left in `images/tmp` is
  removed at the next start. A cover is checked against Steam again once Steam's store has said again where
  it is (every 30 days); a changed cover is a new file, and the old one is removed once no game shows it.
- **Losing it** loses nothing else: the database holds everything the app knows, and the covers are fetched
  again as they are asked for. A backup is optional.
- **Without it**, nothing is kept: each cover is fetched from its source at each request, and the browser keeps
  it for a week.

### The database, when it is not there

The app starts, and `GET /healthz` and the front answer, before the database is reachable; the routes that need
it answer 503 (`database_unavailable`) until it is. The app connects and migrates its schemas as it starts, in
the background, and `GET /readyz` answers 200 once it is done, and 503 again if the database stops answering
later. While a migration runs (an upgrade's may rewrite data and take a while), those routes answer 503
`database_unavailable` with `Retry-After: 2`, and the front asks again by itself for about a minute; no request
holds the migration or is held by it, and no time limit stops it; a server that vanished without closing the
connection is noticed by TCP keepalive, and the migration then fails like any other. While the app is still
connecting, or if the database does not answer, they answer 503 without `Retry-After`, and the next request or
readiness check after five seconds tries again; if a migration fails, the routes keep answering 503 (without
`Retry-After`), the log holds the error and the migration is tried again a minute later. A trouble that lasts is
said once in the log, and again only when it changes; the next attempts that fail the same way are said at debug
level, so a readiness probe does not fill the log. Stopping the app stops a migration under way; the next start
runs what it did not finish.

The connection string is read again for every new connection to the database, and its password is used: a
rotated password is picked up without a restart. Another host, database or user in it is not followed while
the app runs (the log says so): restart the app, which migrates the new database before using it.

## Behind a reverse proxy

Three things depend on where the app stands behind the proxy, and none is guessed:

- **The client's address**, which the sign-in rate limit counts by. The app sees the proxy's address unless the
  proxy is listed in `RESPAWN_TRUSTED_PROXIES`; without it every visitor shares one count, and ten sign-in requests
  a minute lock everybody out. List every proxy on the way, by address or by network. `X-Forwarded-For` is only
  read from a listed proxy, so a visitor cannot choose their own address. The app logs one warning when a request arrives
  with that header from an address that is not listed.
- **Where a state-changing request comes from**: it must come from the site's own pages. Browsers say so
  themselves in the `Sec-Fetch-Site` header, which needs nothing from the proxy. Only a browser too old to send
  it is judged on its `Origin`, compared with the `Host` header: for those, the proxy must pass the original
  `Host` on (nginx: `proxy_set_header Host $host`; Traefik and Caddy do it by default), or their sign-in is
  refused as `cross_site_request`. `X-Forwarded-Host` is not read.
- **The address Steam or a provider sends the browser back to** when a Steam account is linked or someone
  signs in through a provider: set `RESPAWN_PUBLIC_URL` to the address visitors use. Without it they are told
  the address the app itself sees. A link or a sign-in only completes
  through that address: started from another one (the proxy bypassed on the local network), it fails. A
  link in progress does not survive a restart of the app, and is simply started again; for the same reason
  the app runs as one replica.

HTTPS is the proxy's: it holds the certificate, and it is the one to send `Strict-Transport-Security` if you
want browsers to keep to HTTPS. The app does not send it: it often sees only the proxy's plain HTTP, and the
header binds every port of the host name for as long as it says, which only you know is safe.

A header such as `Remote-User` never identifies anyone: who is asking comes from the session cookie only, even
behind a proxy that signs users in.

## Sign-in

**Local accounts.** An e-mail address, a display name and a password of at least
`RESPAWN_PASSWORD_MIN_LENGTH` characters; length is the only password rule. The first account is the
administrator, and registration is closed after it until the administrator opens it, on the account screen or with
`PUT /api/v1/instance/registration`. Passwords are stored as Argon2id hashes, two computed at a time at most: each takes tens of megabytes. After
`RESPAWN_LOCKOUT_THRESHOLD` failed sign-ins an account is locked for `RESPAWN_LOCKOUT_MINUTES`; a locked
account, a wrong password and an unknown e-mail get the same answer.

A password is changed on the account screen, with the current one: a wrong one counts toward the same lock, and
the account's other sessions are closed with the change. There is no reset, since the instance sends no e-mail: a
lost password is lost. When it is the administrator's, the operator makes another account an administrator in
the database: `UPDATE accounts.users SET is_admin = true WHERE email = 'someone@example.org';`.

The display name is what the other members see of an account, and its owner changes it on the account screen or with
`PUT /api/v1/me/display-name`; two members may have the same. It is never the e-mail address unless its owner
types it: an account whose provider gives neither a name nor a user name that may be shown, only an address
say, is called `Player`. An account made through a provider by an earlier version may still have its address as its
name: its owner changes it the same way.

**Two choices, kept on purpose.** A registration with an e-mail that already has an account is refused as
`account_exists`, so whoever may register can learn that an address has an account here: hiding it needs a
message sent to the address, and the instance sends no e-mail. And anyone who knows an address can keep its
account locked by sending wrong passwords; the lock counts per account, not per client, so that guesses from many
client addresses still add up. Both are bounded: registration is closed after the first account, and a closed
registration answers `registration_closed` before it looks at the e-mail, until the administrator opens it;
registration and sign-in share one rate limit per client address (`RESPAWN_AUTH_RATE_LIMIT`), the only bound left
while registration is open; and the lock stops only sign-in with a password, never a sign-in through a provider or
a session already open.

**OpenID Connect.** Optional: each configured provider is a button of the sign-in screen, and a link in the
account menu. The API runs the exchange itself, with ASP.NET Core's OpenID Connect handler: the browser goes to
the provider and comes back to the API (the authorization code flow with PKCE, a state and a nonce), which
redeems the code, checks the ID token (signature, issuer, audience, lifetime, nonce) and opens the session; no
token of the provider reaches the browser. Any provider with a discovery document works. An external identity
is its issuer and subject, never its e-mail: an account is not attached to a provider because the addresses
match, its owner signs in first and then links the provider from the account menu, a route of its own: a
sign-in never links, whatever session the browser carries. A new identity gets an account where registration
is open, or where its provider has `create_accounts`; that account takes the e-mail of the token only when the
provider says it is verified (`email_verified`) and it is an address. A session the browser carried when
someone signs in through a provider is closed, not only replaced.

**Sessions.** A sign-in is an opaque token in an `HttpOnly`, `SameSite=Lax` cookie, valid for
`RESPAWN_SESSION_DAYS`; only its SHA-256 is stored, and signing out deletes it. The account screen also signs out everywhere
else: every other session of the account is deleted, and the browsers that held them are signed out at their next
request.

## API

Everything is under `/api/v1`, described by `GET /api/v1/openapi.json`. The front uses only these routes.
Bodies are JSON, with names in `snake_case`.

`/docs` draws that description in a browser, with Swagger UI, and can try a route with the session of the
browser. The page is open, like the description it reads; it loads nothing from another origin, and it is not
part of the API.

A script or another app reads with a **token** instead of a session: made on the account screen (or with
`POST /api/v1/me/tokens`), it is sent as `Authorization: Bearer rsp_...` and reads for its account on every route
that only reads (`GET`), never as an administrator. Any other route answers it 403 `read_only_token`, and so do the
routes of the tokens themselves and those that start linking a Steam account. Its secret is shown once and kept
hashed; it lasts 30 days, 90, a year or until revoked, as chosen when it is made. A change of password and
"sign out everywhere else" revoke every token of the account.

```bash
curl -H "Authorization: Bearer rsp_..." https://respawn.example.org/api/v1/library/stats
```

| Route | Does |
| --- | --- |
| `GET /api/v1/config` | What the sign-in page may offer: local sign-in, open registration, whether the account created now is the first one, the minimum length of a password, the providers |
| `POST /api/v1/auth/register` | Creates a local account and signs in. With `invitation`, the token of an invitation, while registration is closed too: the invitation is used by the account. While registration is closed, `404` with `invitation_unknown`, `409` with `invitation_used`, `410` with `invitation_expired`, and nothing is created; where it is open, such an invitation changes nothing |
| `POST /api/v1/invitations/check` | Whether an invitation (`{"token": "..."}`) still lets someone in: its `expires_at`, or the same refusals. Counted with the sign-in routes' attempts |
| `POST /api/v1/invitations/hold` | Keeps an invitation (`{"token": "..."}`) for the next sign-in through a provider, in an HttpOnly cookie read only by `GET /api/v1/auth/oidc/{provider}`, for 15 minutes and by the first start that goes on to the provider: the token is never in an address. Checked when it is used. Counted with the sign-in routes' attempts |
| `POST /api/v1/auth/login` | Signs in with a local account. `401` with `invalid_credentials` for a wrong e-mail or password, or an account locked for a while; `403` with `local_sign_in_disabled` where the instance takes no local sign-in. Counted with the sign-in routes' attempts |
| `GET /api/v1/auth/oidc/{provider}` | Signs in through a configured provider, never links (a session the browser carries is closed and replaced). A navigation from the app's pages, not a call: the browser is sent to the provider, then comes back on `return_to` (a path of the app, the home by default), with the outcome in the `provider_sign_in` parameter unless a session was opened: `registration_closed`, `invitation_unknown`, `invitation_used`, `invitation_expired`, `link_provider_first`, `denied`, `failed` or `unavailable`. An invitation held by `POST /api/v1/invitations/hold` lets it create an account while registration is closed, and is used by it (the `invitation_` outcomes say why it did not; where the provider would create the account anyway, such an invitation changes nothing); an account that exists already signs in and leaves it unused. It always answers a redirect, never an error: a start from another site's page, an unknown provider or too many attempts come back as `failed` |
| `GET /api/v1/auth/oidc/{provider}/link` | Links a configured provider to the signed-in account, the same navigation; the account must still be signed in when the browser comes back. The outcome: `linked`, `linked_elsewhere`, `denied`, `failed` (also when nobody is signed in) or `unavailable` |
| `POST /api/v1/auth/logout` | Signs out of this browser |
| `PUT /api/v1/instance/registration` | Opens registration to anyone or closes it (`{"open": true}`), as an administrator: `403` with `forbidden` for any other account. Closed, the providers set to create accounts still do; `/api/v1/config` says which it is |
| `POST /api/v1/instance/invitations` | Makes an invitation, as an administrator: one person may create an account with it while registration is closed, once, within 7 days. Its `token` is in this answer only, kept as a digest |
| `GET /api/v1/instance/invitations` | The invitations still to be used, the oldest first, without their tokens, as an administrator |
| `DELETE /api/v1/instance/invitations/{id}` | Takes back an invitation nobody used, as an administrator: `404` with `invitation_unknown` when there is none such |
| `GET /api/v1/me` | The signed-in account, with the settings of its interface (`settings`: `language`, `theme`, `character`; null while it never chose) and `has_password`: whether it signs in with a local password, which it may then change (false for an account that signs in through a provider only) |
| `GET /api/v1/me/providers` | The providers of `/api/v1/config`, in the same order, each with `linked`: whether the signed-in account already signs in with it |
| `PUT /api/v1/me/settings` | Keeps the three settings of the interface on the signed-in account, together, in place of the ones it had |
| `PUT /api/v1/me/display-name` | Changes the display name of the signed-in account (`{"display_name": "..."}`), which the other members see; not unique. Answers the account as `GET /api/v1/me` does, and closes no session. `422` with `invalid_request` when it has nothing to see, is longer than 100 characters, or holds a control character or one that changes the direction of the text, as at registration |
| `GET /api/v1/me/shares` | What the signed-in account shares with its group: `scopes`, always `library` (the games and their total time), `opinions` (the statuses set by hand, the favourites, the games said to have no end) and `activity` (when the games were played), each `shared` since a moment or private, as every one is at first; the `group`, today the instance's default one, every account's, with its other `members` by display name; and `ask_to_share`, the `new_member` who joined since the account joined or last answered, while it shares no library (null otherwise). The other members read what is shared at `GET /api/v1/members` |
| `PUT /api/v1/me/shares/{scope}` | Shares `library`, `opinions` or `activity` with the group; again keeps when it started. Sharing the library answers the question too. `404` with `unknown_scope` for another word. Answers as `GET` |
| `DELETE /api/v1/me/shares/{scope}` | Makes the scope private again (nothing to do when it was). Answers as `GET` |
| `POST /api/v1/me/shares/prompt` | Answers "not now" to sharing the library: asked again only for someone who joins after. Answers as `GET` |
| `DELETE /api/v1/me/other-sessions` | Signs out everywhere else: closes every session of the signed-in account but this one and revokes its tokens, and answers how many sessions it closed (`{"closed": 2}`) |
| `GET /api/v1/me/tokens` | The account's tokens of the public API that still work, the last made first: each `id`, `name`, `hint` (how it ends, `rsp_…k3Xz`), `created_at`, `expires_at` (null for never) and `last_used_at` (to the minute; null while never). Never a secret, and never an expired token. A session only |
| `POST /api/v1/me/tokens` | Makes a token (`{"name": "...", "expires_in_days": 30}`: 30, 90 or 365, null or absent for no end); `201` with the token as listed and its `secret`, told this once. `409` with `too_many_tokens` past 20; `422` with `invalid_request` for a name as a display name refuses it, or another lifetime. A session only |
| `DELETE /api/v1/me/tokens/{id}` | Revokes a token: its next request is answered 401. `204`; `404` with `unknown_token` for none of the account's. A session only |
| `PUT /api/v1/me/password` | Changes the password of the signed-in account (`{"current_password": "...", "new_password": "..."}`) and closes its other sessions and revokes its tokens; this one stays open. The current one is proven as at a sign-in: `401` with `invalid_credentials` when it is wrong or the account is locked, and a wrong one counts toward the lock. `409` with `no_password` for an account that signs in through a provider only, `422` with `weak_password` for a new one that is too short. Counted with the sign-in routes' attempts. Still allowed while the instance has local sign-in turned off |
| `GET /api/v1/linked-accounts` | The store accounts linked to the signed-in account, the earliest link first: whether a key of the user's own was given (`has_own_key`, never the key), and where its sync stands (`sync`: `running`, the `last` sync that ended, and `last_succeeded_at`, when a sync last recorded a library); when the API answered, on its clock (`answered_at`); and `awaiting_details`, a marker of what the other schedules add to the library list: how many questions to IGDB and to the store's tags about the account's games are still unanswered, which goes down as they are first answered and need not reach zero (no IGDB token, no IGDB). The front asks again every few minutes and reloads the library when a sync ended or this number changed |
| `GET /api/v1/linked-accounts/steam/link` | Links a Steam account. A navigation from the app's pages, not a call: the browser is sent to Steam, then comes back on `return_to` (a path of the app, the home by default) with the outcome in the `steam_link` parameter: `linked`, `linked_elsewhere`, `failed` or `unavailable`. Unlike a provider sign-in it can answer an error: `401` when nobody is signed in, `403` with `cross_site_request` when started from another site's page |
| `POST /api/v1/linked-accounts/{id}/sync` | Reads a linked account's library from its store now, and answers with the sync once it has ended: its `outcome` (`succeeded`, `nothing_visible`, `failed`) and, when it failed, its `error` (`not_configured`, `refused`, `unavailable`, `unreadable`). A store that cannot be read is not an error of the request. Once a minute per linked account (429 with `Retry-After`); 409 `sync_in_progress` while that account is being read |
| `DELETE /api/v1/linked-accounts/{id}` | Unlinks a store account and forgets everything that was read from it |
| `PUT /api/v1/linked-accounts/{id}/key` | Gives the user's own key for that store (`{"key": "..."}`): from then on the only key that reads the account, with no fallback to the instance's; stored encrypted, never answered. 400 `invalid_key` when it is not in the shape of the store's keys, 503 `keys_unavailable` when the instance has no encryption key. Rate-limited with `DELETE` in a bucket of their own |
| `DELETE /api/v1/linked-accounts/{id}/key` | Takes the user's own key away: the instance's key reads the account again |
| `GET /api/v1/library` | The games the signed-in account owns, one item per game with the store entries it is owned through, the playtime each store counts, and `missing_since` on an entry its store no longer lists, and the game's `genres` and `themes` as IGDB names them (empty while IGDB says none) and `normally_seconds`, how long it takes at a normal pace (null while IGDB says none), and `store_tags`, the tags its stores' players gave it, by key (`steam:1628`), the heaviest first, and the game's `status`, `endless_since`, `not_finished` and `favourite_since` as on its page; `sort` (`name`, `playtime`, `last_played`), `offset` and `limit` (100 by default, 500 at most) read it in parts, `total` says how many there are |
| `GET /api/v1/library/maybe-finished` | The games that may be finished, the last played first, each as in the library: played at least as long as IGDB says the game takes at a normal pace (`normally_seconds`), and not finished or dropped by hand, said to have no end, or answered not finished. Each is answered with its status (`finished`), its `endless` mark, or `not-finished` |
| `GET /api/v1/library/next-games` | The games proposed to play next, the closest to the account's taste first, each as in the library `game`, with its `kind` (`never` launched, `to_play` by hand, `paused` before its normal duration, or played with no last session its store dates), its `score` (only the order means something) and its `reason`: in `features` the three at most that weigh most in the score (`store_tag` by key, or an IGDB `genre` or `theme`, a genre or theme named like a tag of the library being the tag) with their `share`, in `like` the two at most played games closest to it. The taste is worked out at each request from the hours played, the statuses finished and dropped and the favourites, over the stores' tags and IGDB's genres and themes, each weighed by how rare it is in the library; a game is scored against the taste without its own part, so the hours of a paused game count for the others, never for itself. Left out: a game being played, finished or dropped by hand, said to have no end, no longer listed by any store, or set aside in the last 30 days (counted in `set_aside` while it would be proposed otherwise). The first six each lead with another feature. `length` (`short` under 10 hours, `medium` 10 to 30, `long` over 30, `unknown`) and `kind`, each repeated for several, keep some of them in the same order (so the first six kept may lead with the same feature); `offset` and `limit` (10 by default, 100 at most) read it in parts, `total` says how many are kept. With `q`, what the account feels like playing in its own words (200 characters at most; blank is none): the candidates that answer it instead, the taste's or not, none spread. Its words are matched against the names of the library's tags, genres and themes (whatever their case, accents or plural) and a closed list of everyday words in French and English for them and for a length; a game is kept by how many of the things asked for it is made of, each by its strongest feature, ordered by that, then by the taste; the reason's `features` are what answered. A length said keeps the games of that length, as `length` does, and both keep. `wish` says what was understood: in `understood`, each term's `words` as written, the `features` any of which answers it (none for a length, or for what no game of the library is made of, which no game answers) and its `length`; in `unknown`, the words left out. Null without `q` |
| `GET /api/v1/wishlist` | The games the signed-in account wishes for, from the wishlists of its linked stores, read once a day: one item per game with its `name` (null while the store has given none), its `priority` (its rank as the account ordered its wishlist, the best of them; 0 when never ranked) and `added_at`, when it was first wished, when the store says. `sort` orders them: `order` (the default), the ranked games first, by rank, then the others, the last wished first; `fit`, the closest to the account's taste first; `discount`, the biggest discount of today first. Each game has its `score` against the taste the next games are proposed by, worked out from the whole library at each request (null when the taste shares nothing with it; a game the library owns too is scored without its own part, as a next game is; a feature no game of the library has counts as rare as one only one game has), and its `reason` as a next game's: what it shares with the taste, and the games played closest to it. Each has `normally_seconds`, how long it takes at a normal pace as IGDB says (null when it does not), and `unplayed`, the games of the library never launched that are close to it whatever the taste, the closest first: three at most, none rather than a weak likeness, each with its `game_id`, `name`, `cover_source` (as in the library) and `normally_seconds`. Each has `steam_os`, whether it runs on SteamOS as Steam found (`compatible`, `unsupported`, null when Steam has not rated it). With `q`, what the account feels like playing, as for the next games: the games that answer it instead, the best answer first whatever `sort` says, the reason's features being what answered, and `wish` says what was understood (null without `q`). `read_at` says when a wishlist was last read, null while none was. A wishlist the store does not show answers no game, as an empty one does. Each game has its `price` in the account's store `country`, null until it was read there: `currency` and every amount in cents (`final_cents`, `original_cents`), `discount_percent` and `discount_ends_at`, the store's lowest of 30 days (`lowest_recent_cents`), the lowest seen since it was first read there (`lowest_seen_cents`, `lowest_seen_at`), `since`, when it began costing that, `free`, `read_at`, and its players' reviews (`review_percent`, `review_count`); a game free or not sold there has no currency nor amounts. `offset` and `limit` (100 by default, 500 at most) read it in parts, `total` says how many there are, and `wished` how many games are wished in all, whatever `q` |
| `GET /api/v1/library/set-aside` | The games set aside in the last 30 days that would be proposed otherwise (not finished or dropped by hand, said to have no end or no longer listed since, and made of a tag, a genre or a theme, which a wish may ask for), the last first, each as in the library `game` with `set_at` and `until`, when it may be proposed again |
| `GET /api/v1/library/stats` | The same library in figures: games, launched and never launched, missing (flagged on every entry), total and recent playtime, games played lately, and `tracking_since`, the earliest reading that listed one of them. What a store said was played lately stops counting once the store's window has passed since that reading (Steam: two weeks), here and in the library |
| `GET /api/v1/library/history` | What was played day by day since `tracking_since`: for each day, the games played and their `seconds`, the earliest day first. A store gives totals and no history, so a day's time is the growth of those totals between two readings in a row, dated in the account's time zone (`library/time-zone`, UTC while it has none) by the day the store says the game was last played when that lies between the two, and otherwise by the later reading: a reading of the small hours holds the evening before it, which stays in its own day, month and year. Totals say no more than that: what was played over several days between two readings, or across midnight, is all of the day it ended; the total a game had at its first reading is not split over time, and days and games with nothing played are left out. `from` and `to` (`YYYY-MM-DD`, both included) ask for a part of it |
| `GET /api/v1/library/years` | What was played year by year, in the account's time zone, the earliest first: for each year its `seconds`, its `source`, the days it covers (`first_day`, `last_day`) and `whole`, whether that is all of it. A year is counted from the store's own review (`review`: Steam's Year in Review, every month of it, from 2022 on) when every linked account has one and no account's review is empty while its own readings counted time in that year, and otherwise from the daily readings (`readings`, from the first reading on); a year before the first reading, from the reviews of the accounts that have one. A review counts every game played, owned or not; the readings count the games of the library |
| `GET /api/v1/library/months/{month}` | What was played in one month (`YYYY-MM`), game by game, the most played first, each with its `name` and its `seconds`; counted as the month's year is in `/library/years`, which `source`, `first_day` and `last_day` say. A month nothing counts (before the first reading in a year with no review, or still to come) answers with `source` null and no game |
| `GET /api/v1/library/time-zone` | The time zone the account's days, months and years are counted in, by its IANA name (`Europe/Paris`), or `null` while it has none and they are UTC's. The front gives an account with none the browser's zone, once, and the account screen lets its owner pick another |
| `PUT /api/v1/library/time-zone` | Counts the account's days in a time zone (`{"time_zone": "Europe/Paris"}`), what was played until then included: the day of every gain of its linked accounts is worked out again (a few seconds for years of daily readings), so a session ending after midnight there counts for the next day, month and year. `400` with `unknown_time_zone` for a name that is not an IANA time zone both the database and the runtime know (an offset written as a name, `UTC+3`, is not one). The sync's own day stays the instance's (04:00 UTC) |
| `GET /api/v1/library/store-country` | The country the account's prices are read in, ISO 3166 two letters (`{"country": "FR", "chosen": true}`): its own, or the instance's (`RESPAWN_STORE_COUNTRY`) while it chose none (`chosen` false) |
| `PUT /api/v1/library/store-country` | Reads the account's prices in a country from now on (`{"country": "FR"}`, whatever the case), in its currency; what was read in another stays, and counts again if the account comes back to it. `422` with `unknown_country` for two letters that are not a country |
| `DELETE /api/v1/library/games/{id}` | Takes a game its store no longer lists out of the library: every entry of it flagged with `missing_since`; an entry a store still lists stays, and the game with it. What was known of it is kept, and no sync puts it back. `404` with `not_in_library`, `409` with `still_listed` when no entry is missing |
| `PUT /api/v1/library/games/{id}` | Puts back everything the account took out of that game, whether its store lists it again or not: an entry the store does not list comes back flagged as missing. `404` with `not_removed` |
| `GET /api/v1/library/removed` | The games the account took out of its library, by name, with the entries taken out (`removed_at`, `listed_again_since`, `notice_dismissed_at`). `back_since` is the notice to show: a store lists the game again since that date, and the notice was not dismissed |
| `DELETE /api/v1/library/removed/{id}/notice` | Dismisses that notice, for good: the game stays out, and nothing its store says later raises it again; the game can still be put back. `404` with `not_removed`, `409` with `not_back` when no store lists it again |
| `GET /api/v1/games/{id}` | One game as the signed-in account sees it: its name and its `stores`, each with whether the game runs on SteamOS as that store found (`steam_os`: `compatible`, `unsupported`, null when it has not rated it), the `entries` it is owned through as in the library (playtime per linked account, `missing_since`) and their total, its `rank` among the games launched, in `removed` what the account took out of its library of it, in `game_data` what IGDB says of it when IGDB knows it (its page, `url`, null when IGDB gave none, `genres`, `themes`, `summary` in English, and in `time_to_beat` how long players took, in seconds, rushing, normally and completely, with how many said it, `released_on` the day it first came out, and in `similar` the games of the account's library IGDB lists as close to it, four at most in IGDB's order, each with its time, its last session, its cover's source and how long it takes at a normal pace), in `covers` the `sources` it has a cover from (the game's own first) and the one the account `chosen`, in `has_hero` whether a source has a wide image for the top of its page, and in `status`, `endless_since`, `not_finished` and `favourite_since` what the account says of it. For any game of the catalogue: one that is not in the library has no entry and no rank. `404` with `unknown_game` |
| `GET /api/v1/games/{id}/hero` | A game's wide image, across the top of its page, as an image: Steam's library hero (1920 x 620) where Steam's store says one is, else IGDB's first artwork (1920 x 1080). Kept, tagged and cached as the game's own cover is; nobody chooses it. The game says `has_hero` when a source has one. `404` with `no_hero` when none has, `503` with `hero_unavailable` when its source does not answer |
| `PUT /api/v1/games/{id}/cover-choice` | Chooses the cover the account sees for that game, by its `source`, one of `covers.sources`; choosing the first, the game's own, is choosing none. For this account alone: the game's page and the library (`cover_source` of each game) show it. Answers the game's `covers`. `409` with `no_such_cover` when the game has no cover from that source |
| `DELETE /api/v1/games/{id}/cover-choice` | Goes back to the game's own cover. Answers the game's `covers` |
| `PUT /api/v1/games/{id}/status` | Sets the game's status by hand (`{"status": "finished"}`: `to_play`, `playing`, `paused`, `finished` or `dropped`), for this account alone, whether the game is in its library or not. It stays until the account takes it away, whatever it plays; the same status again keeps its date. The game's page and each game of the library say it in `status` (`value`, `set_by`: `hand`, and `since`). With `{"since": "..."}` beside it, the status is set with that date, to put back one an earlier read gave (a date to come is taken as now, one before 1970 is refused, 422). While none is set, a game of the library gets one from its sessions (`set_by`: `play`), worked out at each request: `playing` while its last session is less than 30 days old (`since` that session), `paused` after (`since` 30 days after it); a game never launched, or whose store never said when it was last played, has none. Answers the game's `status`, `endless_since`, `not_finished` and `favourite_since`. `404` with `unknown_game` |
| `DELETE /api/v1/games/{id}/status` | Takes away the status set by hand: the game's sessions give it theirs again at once. Answers the same |
| `PUT /api/v1/games/{id}/endless` | Says the game has no end to reach (a sandbox, a game played on and on), for this account alone, apart from its status; `endless_since` on the game's page and in the library. Said again, it keeps its date; a game so marked is never offered as maybe finished. Answers the game's `status`, `endless_since`, `not_finished` and `favourite_since` |
| `DELETE /api/v1/games/{id}/endless` | Takes that back. Answers the same |
| `PUT /api/v1/games/{id}/favourite` | Says the game is a favourite, its *coup de cœur*, for this account alone, whether it is in its library or not and whatever its status; `favourite_since` on the game's page and in the library. Said again, it keeps its date. With `{"since": "..."}`, it is said with that date, to put back one an earlier read gave (a date to come is taken as now, one before 1970 is refused, 422). Answers the game's `status`, `endless_since`, `not_finished` and `favourite_since` |
| `DELETE /api/v1/games/{id}/favourite` | Takes that back. Answers the same |
| `PUT /api/v1/games/{id}/set-aside` | Sets the game aside from the next games, for this account alone: it is not proposed for 30 days, then it is a candidate again like any other. Set aside again, the 30 days start again. `204`; `404` with `unknown_game` |
| `DELETE /api/v1/games/{id}/set-aside` | Takes it back at once (an undo). `204` |
| `PUT /api/v1/games/{id}/not-finished` | Answers that a game offered as maybe finished is not, for this account alone: kept in `not_finished` (`playtime_seconds`, the time played so far, and `at`) on the game's page and in the library. The game is not offered again until played half as long again, or until it has less time than was kept (an account unlinked since): the answer then no longer holds; answered again, the time of now is counted from. With `{"playtime_seconds": ..., "at": "..."}`, the answer an earlier read gave is put back as it was, its time and date (a date to come is taken as now, a time longer than the game was played as that time; a date before 1970 or a time over a century is refused, 422): taking back a later answer brings that one back rather than none. Answers the game's `status`, `endless_since`, `not_finished` and `favourite_since`. `404` with `unknown_game`, or `not_in_library`: a game the account does not own has no time to keep; `409` with `not_played` for a game never played |
| `DELETE /api/v1/games/{id}/not-finished` | Takes that answer back: the game is offered again as long as it may be finished. Answers the same |
| `GET /api/v1/games/{id}/prices` | The prices a game had in the account's store `country`, the earliest first, in `periods`, as the readings of the wished games found them: only the changes are kept, each with its `currency`, `final_cents`, `original_cents` and `discount_percent`, from the reading that found it first (`started_at`) to the one that found it changed (`ended_at`, null while it holds), with the last reading that found it (`last_seen_at`). A game sold through several entries of a store has those of the one it costs least through; one free or no longer sold keeps those it had. Of any game of the catalogue: one never read there with a price has none |
| `GET /api/v1/games/{id}/months` | The months that game was played in, the earliest first, each with its `seconds` and its `source`, counted as in `/library/years`: the months of a year add up to the game's part of that year there. A month with nothing played is left out |
| `GET /api/v1/games/{id}/cover` | A game's cover, as an image (JPEG, PNG or WebP). With `RESPAWN_DATA_DIR` set, the instance keeps each cover it serves: fetched from Steam, or from IGDB when Steam has none, the first time it is asked for, then served from the file with an `ETag` (`304` to a browser that holds it), fetched again once Steam's store said again where it is, and still served when Steam does not answer or no longer has it. Without it, the cover is fetched from its source at each request. `Cache-Control` lets the browser keep it for a week (an hour until Steam's store has said where the cover is, a few minutes after the first sync). `404` with `no_cover` when the game has none, `503` with `cover_unavailable` when its source does not answer, `429` for a client that asks for too many (2000 in a row, then 600 a minute). With `source` (`steam`, `igdb`), the cover of that source alone, as a choice names it, kept apart; the game's own when that source has none or does not answer, which the browser keeps an hour only. For any signed-in account and any game |
| `GET /api/v1/members` | The accounts that share at least one part with a group the signed-in account is in, in the order of their display names: each `account_id`, `display_name`, and whether it shares its `library`, its `opinions` and its `activity`. The signed-in account is never listed, nor an account that shares nothing |
| `GET /api/v1/members/{id}/library` | The library of a member who shares it, as `GET /api/v1/library` reads it (`offset`, `limit`, `sort` by `name` or `playtime`; not `last_played`, which is the activity's): each game with its `stores` and its total time; the status set by hand, `favourite_since` and `endless_since` only with the opinions; `last_played_at`, `recent_playtime_seconds` and the status from play only with the activity. What a part not shared holds is null. `404` with `unknown_member` alike for an account that does not share its library and for one that does not exist |
| `GET /api/v1/store-tags` | The names of the tags the library's games carry in `store_tags`, each `key` with its `names` by language as its store gives them (`en` alone today). The same for every signed-in account |
| `GET /api/v1/credits` | The sources the instance credits, each with its `label` and the `url` it leads to: IGDB once the instance has access to it or holds anything it said, as its terms ask. The front says it under the settings |

Errors always have the same shape, whatever answered:

```json
{"error": {"code": "invalid_credentials", "message": "Wrong e-mail or password, or the account is locked for a while."}}
```

| Status | Codes |
| --- | --- |
| 400 | `invalid_key`, `unknown_time_zone`, `http_error` |
| 401 | `not_signed_in`, `invalid_credentials` |
| 403 | `registration_closed`, `local_sign_in_disabled`, `cross_site_request`, `forbidden`, `read_only_token` |
| 404 | `invitation_unknown`, `unknown_scope`, `unknown_linked_account`, `unknown_game`, `no_cover`, `no_hero`, `not_in_library`, `not_removed`, `unknown_member`, `unknown_token`, `http_error` |
| 405, 408 | `http_error` |
| 409 | `account_exists`, `no_password`, `invitation_used`, `linked_to_another_account`, `sync_in_progress`, `not_played`, `still_listed`, `not_back`, `no_such_cover`, `too_many_tokens` |
| 410 | `invitation_expired` |
| 412, 413, 415, 416 | `http_error` |
| 422 | `invalid_request`, `invalid_email`, `weak_password`, `unknown_country` |
| 429 | `too_many_requests` |
| 500 | `internal_error` |
| 503 | `database_unavailable`, `keys_unavailable`, `cover_unavailable`, `hero_unavailable` |

`http_error` is the code of any status answered without a body of its own: an unknown route (404), a method a
route does not allow (405), a body of a type the route does not read (415), a condition or a range a file does not
meet (412, 416), and a request the server could not read (400, 408, or 413 for a body over 64 KB).

`too_many_requests` says one of two things: too many attempts from the client on the routes `RESPAWN_AUTH_RATE_LIMIT`
counts, or a sync asked for less than a minute after the last one of that linked account
(`POST /api/v1/linked-accounts/{id}/sync`). Both say in `Retry-After` how many seconds to wait.

### The sync

The library of every linked account is read from its store once a day, by the app itself: no cron job, no
other container. A day of the sync starts at 04:00 UTC; a few minutes later each library is read, one after
the other, and an account linked during the day is read within minutes. An app that was stopped reads once
when it is back. Each reading keeps the store's answer as it came, dated, and the history of a library (what
was played, and when) is the difference between two of them: a day that was not read is not recovered,
and what a game was played before the first reading that lists it is not counted (the first session of a
game bought since, or of a free game, which Steam lists once played).
What each game gained is kept with the reading that shows it, so the history, the years and the months add
those up rather than comparing every reading at each request.
What follows a reading (the yearly reviews, the wishlist, the prices, where the covers are, IGDB, the tags)
keeps a rhythm of its own, said below. A reading made on request (`POST /api/v1/linked-accounts/{id}/sync`)
has each of them look at once, not at its next turn, once in each of its periods at most: what is due, and how
much one turn takes, do not change, and readings asked for again and again never double what a source is asked.

- **A store that does not answer** is asked again an hour later. Any other failure (no key, a key refused, an
  answer that cannot be read) waits for the next day, or for `POST /api/v1/linked-accounts/{id}/sync`.
- **A profile that shows nothing** (Steam: "game details" set to private) is its own outcome,
  `nothing_visible`, not a success: the library is left as it was.
- **No sync takes a game out of a library.** A game the store no longer lists (a refund, a share that
  ended, a free weekend over, or an answer cut short that still agrees with itself: the store does not say
  which) stays, flagged: `missing_since` on its entry in `GET /api/v1/library` and in
  `GET /api/v1/games/{id}`, the date of the first full answer that left it out. The flag goes when the
  store lists the game again. Taking it out is its owner's decision
  (`DELETE /api/v1/library/games/{id}`).
- **No sync puts a game back either.** A game its owner took out stays out, whatever the store says
  later. When the store lists it again, `GET /api/v1/library/removed` says so (`back_since`), and its
  owner puts it back or dismisses that notice for good.
- Every sync is kept with its outcome, in the same transaction as what it recorded. Unlinking an account
  forgets its syncs with the rest.
- A sync asked for through the API goes on to its end when the request is given up.
- `GET /api/v1/linked-accounts` says where each account's sync stands. A profile that shows nothing does not
  move `last_succeeded_at`, so an old date there is the sign that something stopped working.

### The years before the first reading

A store that keeps its own review of a year gives the past the readings cannot: Steam's Year in Review, what
was played per month and per game, from 2022 on. The app imports it once per year and linked account, with
the key that reads the library, on a schedule of its own: every fifteen minutes it looks for the linked
accounts that miss a year, so a newly linked account gets its past within minutes of its first sync.

- **The year just over** comes in once Steam has made its review, around the year's end; until then it is
  asked again a day later. From February on, a year Steam still has no review of is kept as a year with
  nothing played, as long as the last sync read the account's library with the same key: a profile Steam
  does not show answers no review either, and is asked again.
- **A failure** (no key, a key refused, Steam not answering) waits a day too, and never touches the daily
  sync: the review comes from a call Steam does not document, which may close without notice.
- Each answer is kept as it came, like a reading. Unlinking an account forgets its reviews with the rest.
- `GET /api/v1/library/years` counts a year the readings reach from the reviews only when every linked
  account has one and no account's review is empty while its own readings counted time in that year (a
  review that says nothing, a call Steam closed or a review made private, hides nothing of what the
  readings counted; an empty review of an account the readings found unplayed is taken at its word), a
  year before them from the accounts that have one, and says of each year whether it is whole. The home
  draws the whole years and names the others.
- One rule counts them all: the months of a game (`GET /api/v1/games/{id}/months`) and the games of a
  month (`GET /api/v1/library/months/{month}`) come from the review when their year does in
  `/library/years`, and from the readings otherwise.

### The wishlists

Each linked Steam account's wishlist is read once a day, apart from the sync, on a schedule of its own: every
fifteen minutes the app looks for the accounts not read since the day began (04:00 UTC, as the sync's). Steam answers a public
wishlist with no key, so the instance's key is never sent for it; an owner's own key is, when they gave one.

- A wished game becomes a game of the catalogue like any other, named by Steam's store, so its cover, what
  IGDB knows of it and its tags reach it as they reach the library. A game already named keeps its name;
  one the store could not name today stays without one until a later reading names it.
- Each reading replaces the last: a game bought, or taken out of the wishlist, leaves it. A wishlist made
  private answers like an empty one, and empties the list.
- **A failure** is asked again an hour later, and never touches the daily sync. Each answer is kept as it
  came, like a reading; unlinking an account forgets its wishlist with the rest.

### The prices

The wished games' prices are read apart from the sync and the wishlists, on a schedule of their own: every
fifteen minutes the app looks for the wished games not read today (the sync's day, from 04:00 UTC) in the
country of an account that wishes them, and asks Steam's store about them, 200 at most a turn per country, 50 a
request. Neither question takes a key.

- **Per country.** A store prices a game by the country it sells it in, in that country's currency, which is not
  always the country's own (Steam sells in dollars in much of Latin America): each account chooses its country,
  and the instance's (`RESPAWN_STORE_COUNTRY`, `US` by default) holds until it does. A game wished in two
  countries is read in both.
- **A discount that ends** is read again once it has, the same day, rather than the next morning; and every
  hour while Steam still gives it.
- **Only changes are kept**: the price as it stands, and each price a game had with when it began and ended, so
  "the lowest seen" counts from the first reading in that country, and is dated by the last reading that found
  it. Beside it, Steam's own lowest of 30 days.
- A game sold alone and in a bundle costs what it costs alone. A failure is asked again an hour later, and so is a
  game the answer left out, which keeps the price it had; each answer is kept as it came, as the instance's, for 90 days.

### Where the covers are

Steam's store says where each game's cover is, apart from the sync: every five minutes the app looks for
the linked accounts whose games' covers it has not asked about lately, and asks Steam's store about them,
with no key. A newly synced library gets its covers within minutes; the answer is asked again after 30 days,
and a store that does not answer is tried again later, without touching the sync. Until the store has said,
a cover is looked for at Steam's usual address.

Steam's cover comes first: it is the art made for a library. A game Steam has none for shows IGDB's, from
IGDB's image host with no token, once IGDB was asked about the game (below); it is kept under
`images/cover/igdb/` like Steam's under `images/cover/steam/`, and gives way to Steam's when Steam's store
later names one. A Steam cover the instance kept is never replaced by IGDB's, even once Steam no longer
has it.

An account may choose, game by game, the cover it sees: pressing a game's cover on its page shows those of
its sources side by side. The choice is that account's alone, and the library follows it. The cover of the
source chosen is kept beside the game's own (the same file when they are one image), and asked for again
the same way.

### What IGDB says of the games

With IGDB's client id and secret, the app asks IGDB about the catalogue's games apart from the sync: every
five minutes it takes up to `RESPAWN_IGDB_GAMES_PER_TURN` games never asked about, then the ones asked about
the longest ago, and asks which IGDB game each one is, then that game's name, page, cover, genres, themes,
summary (in English), the day it first came out, the games IGDB lists as similar, and how long players took
to finish it.

- **Once for the instance.** What IGDB says of a game is kept once, whoever owns it. Two store games IGDB
  takes for the same game share what it says of it and stay two games: nothing is merged. A store game IGDB
  knows as several is taken as the one with the smallest id.
- **Asked again** after 30 days for a game IGDB knows, after 7 for one it does not, which it may add later.
  A game IGDB names but says nothing of counts as one it does not know, and what IGDB said of a game no
  store game is any more is forgotten.
- **A failure** (IGDB refusing the instance's access or not answering) is said once in the log and tried
  again an hour later; nothing of the batch it failed on is kept, and the sync never waits for it. Games
  whose answer cannot be read three turns in a row are set aside as asked, keeping what IGDB said of them
  before, for the games after them to be asked about.
- Each answer is kept as it came, like a reading. It shows as a game's cover where Steam has none, as its
  link to IGDB, and on the game's page as its genres and themes, its summary, the month it came out, its
  durations and, of the games IGDB lists as similar, the first four the account owns; the library
  can be narrowed to a genre or a theme. When two store games of one game are known to IGDB, the page shows
  what IGDB says of the first, in the order its covers are looked for, never fields of both.

### The tags Steam's players gave the games

Apart from the sync, every five minutes the app asks Steam's store for the tags of up to 200 games of the
catalogue, never asked first, then the ones asked the longest ago: each game's twenty tags as its store page
shows them, the heaviest first, and the names of Steam's tags in English, whatever the language of the front. With the
tags comes whether Valve found that the game runs on SteamOS (`steam_os`). Neither question
takes a key, and neither is in Valve's documentation (the store's own pages ask them); the Steam Web API's
terms apply.

- **Once for the instance**, by store game, whoever owns it; asked again after 30 days, the new answer taking
  the place of the old.
- **A failure** is said once in the log and tried again an hour later; nothing of the batch it failed on is
  kept, and the sync never waits for it. A game an answer leaves out keeps what it had, and is asked
  about again after 30 days.
- Each answer is kept as it came, like a reading. The library is narrowed by them (`store_tags` on each game,
  their names at `GET /api/v1/store-tags`).

These schedules (the sync, the yearly reviews, the covers, IGDB, the stores' tags, the removal of the instance's
old answers, the encryption key while it is changed, the accounts' upkeep) live in the app's process, which is
one more reason the app runs as one replica.

A breaking change to these routes means a new version beside `/api/v1`, not a change to it.

## How it is built

.NET 11 and ASP.NET Core, PostgreSQL through EF Core, and an Angular front. The app is one process, split by
responsibility rather than by layer: each module is hexagonal, a core with its use cases and ports, and
adapters around it.

| Project | Holds |
| --- | --- |
| `Respawn.Host` | Composition only: the HTTP pipeline, one registration per module, the front's files |
| `Respawn.Persistence` | The database connection: opened and the schemas migrated in the background from the start, a rotated password followed |
| `Respawn.SharedKernel` | What modules and the host agree on: the error format, the database contracts, what a navigation may come back to, a query's closed list of words |
| `Modules/Accounts` | Accounts, sign-in and groups: a core, its infrastructure (EF Core, ASP.NET Core Identity) and its API, which runs the sign-in through a provider |
| `Modules/Games` | The catalogue and the libraries: games, linked store accounts, what each source answered, the sync and what each game gained by each reading, the yearly reviews, the covers, what IGDB says, the tags the stores' players gave, what each account says of a game (its status, a game with no end, a favourite, a game set aside from the next games), the games that may be finished and the games to play next, and what is read back of it all; with its connectors, one project per outside source (`Respawn.Games.Steam`, `Respawn.Games.Igdb`). [CONTRIBUTING.md](CONTRIBUTING.md#layout) has each project |
| `Modules/<Name>/Respawn.<Name>.Tests` | The tests of a module, which start the real app against a real PostgreSQL |
| `Respawn.Tests`, `Respawn.Testing` | The tests of the host and of the architecture rules; what every test project shares |
| [`frontend/`](frontend/README.md) | The front: Angular 22, Tailwind 4, Transloco and Vitest, in three packages (the app, the base components and design tokens, the API: its types, its client and each feature's queries) |

The image builds the front and the app serves it: its files at the root, and its document for every address
that is neither a file nor under `/api`, `/healthz`, `/readyz` or `/docs`, so the front routes its own screens and a reload lands
on the same one. The document is written with a nonce of its own at each answer, which the content
security policy needs to let the front's component styles through and nothing else. Its settings (the theme: the system's, dark or light; the character of the labels; the
language) are kept on the account, and in the browser, which shows them from the first frame; a sign-in brings the account's. Its types come from `frontend/openapi.json`, a copy of the
description the API serves, which the CI compares with the build. `/foundations`, in the development
build only, shows the type styles and every base component.

A module owns one PostgreSQL schema and its migrations, and never reads another module's tables. These rules
are tests: the build fails when a project references what it should not.
[CONTRIBUTING.md](CONTRIBUTING.md) has the details and says how to add a module.

## Images and releases

The image is `ghcr.io/thomas-lg-lab/respawn`.

| Tag | Follows |
| --- | --- |
| `edge`, `sha-<commit>` | `main`: every merged change |
| `X.Y.Z`, `X.Y`, `X`, `latest` | Published releases (`latest` leaves pre-releases out) |

Merging is not releasing: a release is published by hand from its draft, whose notes are written from the
titles of the merged pull requests (the first release, `v0.1.0`, had no earlier one to compare with: its notes
were written by hand). Every image is built by the CI after the checks pass, then started as it
is meant to run (non-root, read-only filesystem, no database, no secret) and scanned before it is pushed.
The image is published for amd64 and arm64, and only the amd64 one is started, tested and scanned by the CI: the
arm64 one is built from the same sources and never run before it is pushed.

## Development

The checks need Docker only, for the backend and for the front; [CONTRIBUTING.md](CONTRIBUTING.md) has the
commands, the layout and the rules, and [AGENTS.md](AGENTS.md) the conventions of the code.
Changes go through a pull request whose title follows [Conventional Commits](https://www.conventionalcommits.org).

## Security

Report a vulnerability privately: [SECURITY.md](SECURITY.md).

## License

Copyright (C) 2026 thomas-lg. Released under the GNU Affero General Public License, version 3 or (at your
option) any later version ([LICENSE](LICENSE)): anyone who runs a modified version as a network service must
offer its source to the users of that service.

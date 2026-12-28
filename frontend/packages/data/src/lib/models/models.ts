/**
 * The models of the public API, under the names the front uses.
 *
 * Their shapes are not written here: they come from `api-types.ts`, which
 * `npm run gen:api` generates from `openapi.json`, the API's own description. A change of
 * the API that is regenerated changes these types with it, and what no longer fits fails to
 * compile. Fields are in snake_case, as the API sends them.
 */
import type { components, paths } from './api-types';

type Schemas = components['schemas'];

/** The signed-in account (`GET /api/v1/me`, and the answer to a sign-in). */
export type Account = Schemas['UserResponse'];

/**
 * The settings of the interface kept on the account: `null` on an account that never chose,
 * where the browser's own choices apply.
 */
export type AccountSettings = Schemas['SettingsResponse'];

/** The three settings together, in place of the account's (`PUT /api/v1/me/settings`). */
export type SettingsRequest = Schemas['SettingsRequest'];

/** What the sign-in page may offer (`GET /api/v1/config`). */
export type SignInOptions = Schemas['ConfigResponse'];

/** A provider as the signed-in account sees it: linked to it or not (`GET /api/v1/me/providers`). */
export type AccountProvider = Schemas['AccountProviderResponse'];

/** How many other sessions a "sign out everywhere else" closed (`DELETE /api/v1/me/other-sessions`). */
export type SessionsClosed = Schemas['SessionsClosedResponse'];

/** One page of the library (`GET /api/v1/library`). */
export type Library = Schemas['LibraryResponse'];

/** A game of the library, whatever the stores it is owned on: its totals add up its entries. */
export type LibraryGame = Schemas['LibraryGameResponse'];

/**
 * The games that may be finished (`GET /api/v1/library/maybe-finished`): played at least as
 * long as IGDB's normal pace says, the last played first, each as in the library.
 */
export type MaybeFinished = Schemas['MaybeFinishedResponse'];

/**
 * The names of the tags the stores' players gave the games (`GET /api/v1/store-tags`): a game
 * carries its tags by key in `store_tags`.
 */
export type StoreTags = Schemas['StoreTagsResponse'];

/** One of those tags: its key, and its name by language as its store gives it. */
export type StoreTag = Schemas['StoreTagResponse'];

/** A game as one linked account owns it on one store. */
export type LibraryEntry = Schemas['LibraryEntryResponse'];

/** The figures of the library (`GET /api/v1/library/stats`). */
export type LibraryStats = Schemas['LibraryStatsResponse'];

/**
 * What was played day by day since the first sync (`GET /api/v1/library/history`). A day's
 * time is what the reading of that day found more than the one before; days are in UTC.
 */
export type LibraryHistory = Schemas['LibraryHistoryResponse'];

/** A day something was played, and the games it was. */
export type HistoryDay = Schemas['HistoryDayResponse'];

/**
 * What was played year by year (`GET /api/v1/library/years`): the years Steam's Year in Review
 * covers, whole, then the years from the first sync on, counted day by day.
 */
export type LibraryYears = Schemas['LibraryYearsResponse'];

/**
 * The time zone the account's days, months and years are counted in
 * (`GET /api/v1/library/time-zone`): its IANA name, or null while it has none and they are UTC's.
 */
export type TimeZone = Schemas['TimeZoneResponse'];

/** A year of it: its time, where it was counted from, and the days it covers. */
export type LibraryYear = Schemas['YearResponse'];

/**
 * One game as the signed-in account sees it (`GET /api/v1/games/{id}`): the catalogue's record,
 * the entries it is owned through, their total, its rank among the games launched, and
 * `removed` when the account took it out of the library.
 */
export type Game = Schemas['GameResponse'];

/**
 * A game's covers: the sources it has one from, the game's own first, and the one the account
 * chose among the others (null while it chose none).
 */
export type GameCovers = Schemas['GameCoversResponse'];

/**
 * What the game database (IGDB) says of a game, in its own words (English): its page there, its
 * genres and themes, what it is about, and how long players say it takes.
 */
export type GameData = Schemas['GameDataResponse'];

/** How long players took to finish a game, in seconds, at three paces; each null when nobody said. */
export type TimeToBeat = Schemas['TimeToBeatResponse'];

/** A game of the account's library that the game database lists as close to the one shown. */
export type SimilarGame = Schemas['SimilarGameResponse'];

/** The sources the instance credits (`GET /api/v1/credits`). */
export type Credits = Schemas['CreditsResponse'];

/** One of them: its name as people know it, and its home page. */
export type Credit = Schemas['CreditResponse'];

/**
 * What the account says of a game, as the game's route and the routes that change it answer:
 * its status, since when it says the game has no end, and its last "not finished".
 */
export type GameStanding = Schemas['GameStandingResponse'];

/**
 * A game's status: set by hand, or worked out from its sessions (`set_by: 'play'`, playing or
 * paused only) while none is set by hand.
 */
export type GameStatus = Schemas['GameStatusResponse'];

/** An answer that a game offered as maybe finished is not: the time played then, and when. */
export type NotFinished = Schemas['NotFinishedResponse'];

/** The five words of a status. */
export type StatusValue = GameStatus['value'];

/** What was played of a game month by month (`GET /api/v1/games/{id}/months`), the earliest first. */
export type GameMonths = Schemas['GameMonthsResponse'];

/** A month of it: its first day, its time, and where it was counted from. */
export type GameMonth = Schemas['GameMonthResponse'];

/** The games played in one month (`GET /api/v1/library/months/{month}`), the most played first. */
export type LibraryMonth = Schemas['LibraryMonthResponse'];

/** The linked store accounts (`GET /api/v1/linked-accounts`). */
export type LinkedAccounts = Schemas['LinkedAccountsResponse'];

/** A store account linked to the signed-in account, with the state of its sync. */
export type LinkedAccount = Schemas['LinkedAccountResponse'];

/**
 * One reading of a linked account's library, finished. `outcome` is `succeeded`,
 * `nothing_visible` (the store showed no game: a private profile looks the same) or `failed`,
 * and then `error` says why: `not_configured`, `refused`, `unavailable` or `unreadable`.
 */
export type SyncRun = Schemas['SyncRunResponse'];

/**
 * A part of the games proposed to play next (`GET /api/v1/library/next-games`): how many are
 * proposed in all once filtered, how many were set aside, and the games of this part, the
 * closest to the account's taste first.
 */
export type NextGames = Schemas['NextGamesResponse'];

/**
 * A game proposed to play next: the game as in the library, why it is a candidate (`kind`:
 * never launched, set to play by hand, or paused), its score, and its reason as data.
 */
export type NextGame = Schemas['NextGameResponse'];

/** Why a game is a candidate: never launched, set to play by hand, or paused. */
export type NextGameKind = NextGame['kind'];

/**
 * A wish as the API understood it: the words it understood, each with the features it asks for
 * or a length, and the words it did not know.
 */
export type Wish = Schemas['WishResponse'];

/** Words of a wish understood: the features any of which answers them, or a length. */
export type WishTerm = Schemas['WishTermResponse'];

/**
 * What weighs most in a proposal: a feature of the game (a store's tag by key, or a genre or
 * a theme by its English name) and its share of the score.
 */
export type ReasonFeature = Schemas['ReasonFeatureResponse'];

/** A game played that the proposal is close to, and the time played on it. */
export type LikeGame = Schemas['LikeGameResponse'];

/** The lengths the next games can be kept by, at IGDB's normal pace. */
export type GameLength = NonNullable<
  NonNullable<paths['/api/v1/library/next-games']['get']['parameters']['query']>['length']
>[number];

/** The games set aside from the next games (`GET /api/v1/library/set-aside`), the last first. */
export type SetAside = Schemas['SetAsideResponse'];

/** A game set aside: the game as in the library, when it was, and when it may be proposed again. */
export type SetAsideGame = Schemas['SetAsideGameResponse'];

export type LoginRequest = Schemas['LoginRequest'];
export type RegisterRequest = Schemas['RegisterRequest'];
export type PasswordRequest = Schemas['PasswordRequest'];
export type DisplayNameRequest = Schemas['DisplayNameRequest'];

/** The one error format: `{"error": {"code", "message"}}`. */
export type ApiError = Schemas['ErrorResponse'];

/**
 * What the account shares with its group, the group itself (its name, its other members by
 * display name) and whether to ask the owner to share their library (`GET /api/v1/me/shares`).
 */
export type Shares = Schemas['SharesResponse'];

/** One scope of it, shared or not, and since when. */
export type Share = Schemas['ShareResponse'];

/** An invitation still to be used, as its administrator lists it: never its token. */
export type Invitation = Schemas['InvitationResponse'];

/** An invitation just made: its token is told this once, and the link is built from it. */
export type NewInvitation = Schemas['NewInvitationResponse'];

/** A valid invitation: until when it lets someone in. */
export type InvitationCheck = Schemas['InvitationCheckResponse'];

/**
 * A token of the public API, as its owner sees it: its name, how it ends (`hint`), when it was
 * made, when it expires (`null` for never) and when it was last used; never its secret.
 */
export type ApiToken = Schemas['ApiTokenResponse'];

/** The account's tokens that still work, the last made first. */
export type ApiTokens = Schemas['ApiTokensResponse'];

/** A token just made, with its secret: the only time it is told. */
export type NewApiToken = Schemas['NewApiTokenResponse'];

/** A token to make: its name, and how many days it lasts (30, 90, 365, or `null` for no end). */
export type ApiTokenRequest = Schemas['ApiTokenRequest'];

/** What can be shared, each on its own: the games and their time, the opinions, when they were played. */
export type ShareScope = 'library' | 'opinions' | 'activity';

/** A member who shares something with the account, and which parts (`GET /api/v1/members`). */
export type Member = Schemas['MemberResponse'];

/** The members who share something with the account, in the order of their display names. */
export type Members = Schemas['MembersResponse'];

/** A page of a member's library, with whose it is (`GET /api/v1/members/{id}/library`). */
export type MemberLibrary = Schemas['MemberLibraryResponse'];

/** A game of a member's library: what a part they do not share holds is `null`. */
export type MemberGame = Schemas['MemberGameResponse'];

/**
 * The games the account wishes for (`GET /api/v1/wishlist`), from the wishlists of its linked
 * stores: how many in all, when a wishlist was last read, the country the prices are in, and what
 * was understood of a wish.
 */
export type Wishlist = Schemas['WishlistResponse'];

/**
 * A wished game: its rank in the account's wishlists, its price in the account's country, its
 * score against the taste of the library (null when it shares nothing with it) and its reason.
 */
export type WishedGame = Schemas['WishedGameResponse'];

/** A game's price in a country, every amount in cents, with its lowest seen and its reviews. */
export type GamePrice = Schemas['GamePriceResponse'];

/** The order of the wishlist: as the account ordered it, closest to its taste, or biggest discount. */
export type WishlistSort = 'order' | 'fit' | 'discount';

/** The prices a game had in the account's country (`GET /api/v1/games/{id}/prices`). */
export type PriceHistory = Schemas['PriceHistoryResponse'];

/** A price a game had, from the reading that found it first to the one that found it changed. */
export type PricePeriod = Schemas['PricePeriodResponse'];

// The outside sources of compose.yml, answered from memory: Steam's Web API, store, image host and
// sign-in, Twitch's token, IGDB's API and image host. One HTTPS server, the source told by the Host
// header. Every game, id and figure is invented; the answers keep the shape the real ones have, as
// the connectors' recorded answers do (backend/Modules/Games/Respawn.Games.Tests/Recorded).
import fs from 'node:fs';
import https from 'node:https';

const STEAM_ID = '76561190000424242';
const STARTED = Math.floor(Date.now() / 1000);
const DAY = 86400;

const TAGS = {
  7001: 'RPG',
  7002: 'Adventure',
  7003: 'Open World',
  7004: 'Story Rich',
  7005: 'Puzzle',
  7006: 'Cozy',
  7007: 'Roguelike',
  7008: 'Pixel Graphics',
};

// os: Steam's steam_os_compat_category (2 runs, 1 does not), left out when Steam does not say.
// times: IGDB's times to beat, in seconds (hastily, normally, completely), when it has them.
const OWNED = [
  {
    id: 9100001,
    name: 'Emberfall Odyssey',
    minutes: 31240,
    recent: 640,
    last: STARTED - 2 * 3600,
    tags: [7001, 7002, 7003, 7004],
    os: 2,
    times: [140000, 250000, 520000],
  },
  {
    id: 9100002,
    name: 'Clockwork Garden',
    minutes: 4210,
    recent: 180,
    last: STARTED - DAY,
    tags: [7006, 7005],
    os: 2,
    times: [36000, 54000, 90000],
  },
  {
    id: 9100003,
    name: 'The Unreasonably Long Chronicle of Captain Marrowbone and the Salt Road',
    minutes: 2330,
    last: STARTED - 21 * DAY,
    tags: [7002, 7003, 7004],
    os: 1,
  },
  { id: 9100004, name: 'Pixel Pilgrims', minutes: 0, tags: [7007, 7008, 7001], os: 2 },
  { id: 9100005, name: 'Glimmerdeep', minutes: 0, tags: [7001, 7003, 7004] },
];
const WISHED = [
  {
    id: 9200001,
    name: 'Kiteback Canyon',
    tags: [7001, 7002, 7003],
    os: 2,
    price: 2999,
    discount: 40,
  },
  { id: 9200002, name: 'Harbor of Small Hours', tags: [7006, 7005], os: 1, price: 2499 },
];
const GAMES = new Map([...OWNED, ...WISHED].map((game) => [game.id, game]));
const igdbId = (game) => game.id - 9000000;
const BY_IGDB = new Map([...GAMES.values()].map((game) => [igdbId(game), game]));

function ownedGames() {
  const games = OWNED.map((game) => ({
    appid: game.id,
    name: game.name,
    ...(game.recent ? { playtime_2weeks: game.recent } : {}),
    playtime_forever: game.minutes,
    rtime_last_played: game.last ?? 0,
  }));
  return { response: { game_count: games.length, games } };
}

function wishlist() {
  const items = WISHED.map((game, at) => ({
    appid: game.id,
    priority: at + 1,
    date_added: STARTED - (at + 1) * 30 * DAY,
  }));
  return { response: { items } };
}

function purchaseOption(game) {
  const final = game.discount ? Math.round((game.price * (100 - game.discount)) / 100) : game.price;
  const option = {
    packageid: game.id - 8000000,
    purchase_option_name: game.name,
    final_price_in_cents: String(final),
    original_price_in_cents: String(game.price),
    included_game_count: 1,
    lowest_recent_price_in_cents: String(final),
  };
  if (game.discount) {
    option.discount_pct = game.discount;
    option.active_discounts = [
      {
        discount_amount: String(game.price - final),
        discount_description: '#discount_desc_preset_special',
        discount_end_date: STARTED + 5 * DAY,
      },
    ];
  }
  return option;
}

/** IStoreBrowseService/GetItems: each connector asks for its own part of an item. */
function storeItems(input) {
  const wanted = input.data_request ?? {};
  const store_items = (input.ids ?? []).map(({ appid }) => {
    const game = GAMES.get(appid);
    if (!game) return { id: appid, success: 15, visible: false, name: '', appid: 0 };
    const item = {
      item_type: 0,
      id: appid,
      success: 1,
      visible: true,
      name: game.name,
      appid,
      type: 0,
    };
    if (wanted.include_assets) {
      item.assets = {
        asset_url_format: `steam/apps/${appid}/\${FILENAME}?t=${STARTED}`,
        header: 'header.jpg',
        library_capsule: 'library_600x900.jpg',
        library_hero: 'library_hero.jpg',
      };
    }
    if (wanted.include_tag_count) {
      item.tags = game.tags.map((tagid, at) => ({ tagid, weight: 1000 - at * 100 }));
      item.tagids = game.tags;
    }
    if (wanted.include_platforms) {
      item.platforms = { windows: true, steamos_linux: game.os === 2, vr_support: {} };
      if (game.os !== undefined) item.platforms.steam_os_compat_category = game.os;
    }
    if (wanted.include_all_purchase_options && game.price && input.context?.country_code) {
      item.best_purchase_option = purchaseOption(game);
      item.purchase_options = [item.best_purchase_option];
    }
    return item;
  });
  return { response: { store_items } };
}

/** store.steampowered.com/api/appdetails, asked for the prices' currency. */
function appDetails(ids) {
  return Object.fromEntries(
    ids.map((id) => {
      const game = GAMES.get(id);
      if (!game?.price) return [id, { success: Boolean(game), data: [] }];
      const option = purchaseOption(game);
      const price_overview = {
        currency: 'USD',
        initial: game.price,
        final: Number(option.final_price_in_cents),
        discount_percent: game.discount ?? 0,
      };
      return [id, { success: true, data: { price_overview } }];
    }),
  );
}

/** The ids an Apicalypse query asks for: `where <field> = (1,2,3)`. */
function asked(query, field) {
  const list = new RegExp(`${field}\\s*=\\s*\\(([^)]*)\\)`).exec(query)?.[1] ?? '';
  return list
    .split(',')
    .map((id) => id.trim().replaceAll('"', ''))
    .filter(Boolean);
}

function igdb(path, query) {
  if (path === '/v4/external_games') {
    if (/offset\s+[1-9]/.test(query)) return [];
    return asked(query, 'uid')
      .map((uid) => GAMES.get(Number(uid)))
      .filter(Boolean)
      .map((game) => ({
        id: 800000 + igdbId(game),
        game: igdbId(game),
        uid: String(game.id),
        external_game_source: 1,
      }));
  }
  if (path === '/v4/games') {
    return asked(query, 'id')
      .map((id) => BY_IGDB.get(Number(id)))
      .filter(Boolean)
      .map((game) => {
        const slug = game.name.toLowerCase().replaceAll(/[^a-z0-9]+/g, '-');
        return {
          id: igdbId(game),
          name: game.name,
          slug,
          url: `https://www.igdb.com/games/${slug}`,
          summary: `${game.name}: a summary invented for the end-to-end tests.`,
          genres: [{ id: 12, name: 'Role-playing (RPG)' }],
          themes: [{ id: 17, name: 'Fantasy' }],
          similar_games: [...BY_IGDB.keys()].filter((id) => id !== igdbId(game)),
          first_release_date: Date.UTC(2021, 4, 12) / 1000,
          cover: { id: 100000 + igdbId(game), image_id: `co${game.id}` },
        };
      });
  }
  if (path === '/v4/game_time_to_beats') {
    return asked(query, 'game_id')
      .map((id) => BY_IGDB.get(Number(id)))
      .filter((game) => game?.times)
      .map((game) => ({
        id: 9000 + igdbId(game),
        game_id: igdbId(game),
        hastily: game.times[0],
        normally: game.times[1],
        completely: game.times[2],
        count: 40,
      }));
  }
  return null;
}

/** Steam's sign-in page: one button, which sends the browser back as Steam does once signed in. */
function signInPage(query) {
  const back = new URL(query.get('openid.return_to'));
  const claimed = `https://steamcommunity.com/openid/id/${STEAM_ID}`;
  for (const [name, value] of Object.entries({
    'openid.ns': 'http://specs.openid.net/auth/2.0',
    'openid.mode': 'id_res',
    'openid.op_endpoint': 'https://steamcommunity.com/openid/login',
    'openid.claimed_id': claimed,
    'openid.identity': claimed,
    'openid.return_to': query.get('openid.return_to'),
    'openid.response_nonce': `${new Date().toISOString().slice(0, 19)}Zabcdefgh`,
    'openid.assoc_handle': '1234567890',
    'openid.signed': 'signed,op_endpoint,claimed_id,identity,return_to,response_nonce,assoc_handle',
    'openid.sig': 'c2lnbmF0dXJl',
  })) {
    back.searchParams.set(name, value);
  }
  const address = back.href.replaceAll('&', '&amp;').replaceAll('"', '&quot;');
  return `<!doctype html><title>Steam (end-to-end tests)</title><a href="${address}">Sign In</a>`;
}

// One pixel: the tests measure the screens, not the images.
const PIXEL = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNgaGD4DwAChAGAZHLxQQAAAABJRU5ErkJggg==',
  'base64',
);

const json = (value, status = 200) => ({
  status,
  type: 'application/json; charset=utf-8',
  body: JSON.stringify(value),
});
const text = (body, type) => ({ status: 200, type: `${type}; charset=utf-8`, body });

function answer(request, host, url, body) {
  const [path, query] = [url.pathname, url.searchParams];
  const mine = query.get('steamid') === STEAM_ID;
  switch (`${request.method} ${host}${path}`) {
    case 'GET api.steampowered.com/IPlayerService/GetOwnedGames/v1/':
      return request.headers['x-webapi-key']
        ? json(mine ? ownedGames() : { response: {} })
        : json({}, 403);
    case 'GET api.steampowered.com/ISaleFeatureService/GetUserYearInReview/v1/':
      return json({ response: {} });
    case 'GET api.steampowered.com/IWishlistService/GetWishlist/v1/':
      return json(mine ? wishlist() : { response: {} });
    case 'GET api.steampowered.com/IStoreBrowseService/GetItems/v1/':
      return json(storeItems(JSON.parse(query.get('input_json') ?? '{}')));
    case 'GET api.steampowered.com/IStoreService/GetTagList/v1/': {
      const tags = Object.entries(TAGS).map(([tagid, name]) => ({ tagid: Number(tagid), name }));
      return json({ response: { version_hash: String(STARTED), tags } });
    }
    case 'GET store.steampowered.com/api/appdetails':
      return json(appDetails((query.get('appids') ?? '').split(',').filter(Boolean).map(Number)));
    case 'GET steamcommunity.com/openid/login':
      return text(signInPage(query), 'text/html');
    case 'POST steamcommunity.com/openid/login':
      return text('ns:http://specs.openid.net/auth/2.0\nis_valid:true\n', 'text/plain');
    case 'POST id.twitch.tv/oauth2/token':
      return json({ access_token: 'e2e0token0nobodys', expires_in: 5000000, token_type: 'bearer' });
  }
  if (request.method === 'POST' && host === 'api.igdb.com') {
    const rows = igdb(path, body);
    if (rows) return json(rows);
  }
  if (request.method === 'GET' && ['shared.steamstatic.com', 'images.igdb.com'].includes(host)) {
    return { status: 200, type: 'image/png', body: PIXEL };
  }
  return json({ error: 'unknown to the test sources', host, path }, 404);
}

const tls = {
  key: fs.readFileSync('/certs/sources.key'),
  cert: fs.readFileSync('/certs/sources.pem'),
};
const server = https.createServer(tls, (request, response) => {
  const chunks = [];
  request.on('data', (chunk) => chunks.push(chunk));
  request.on('end', () => {
    const host = (request.headers.host ?? '').split(':')[0].toLowerCase();
    const url = new URL(request.url, `https://${host || 'unknown'}`);
    let answered;
    try {
      answered = answer(request, host, url, Buffer.concat(chunks).toString('utf8'));
    } catch (error) {
      answered = json({ error: 'the test sources broke', detail: String(error) }, 500);
    }
    response.writeHead(answered.status, { 'content-type': answered.type });
    response.end(answered.body);
    console.log(`${request.method} ${host}${url.pathname} -> ${answered.status}`);
  });
});
server.listen(443, () => console.log('The test sources are listening.'));
for (const signal of ['SIGTERM', 'SIGINT']) process.on(signal, () => process.exit(0));

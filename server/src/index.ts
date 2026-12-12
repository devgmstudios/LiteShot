// LiteShot update server and website: serves signed channel manifests and release files from R2, and the site
// in public/ as static assets.
//   releases/{version}/{file}   release binaries
//   channels/{channel}.json     signed envelope { payload, signature }, stored and served verbatim; "stable" is the
//                               Windows app, "mac" the Mac app
// The worker never verifies signatures; the app does. Downloads are counted in D1 (STATS), per day and file, and so
// are copies in use: a copy's first update check of the day carries a random install id.

interface Env {
  RELEASES: R2Bucket;
  ASSETS: Fetcher;
  STATS?: D1Database;
  PUBLISH_TOKEN?: string;
}

type Handler = (req: Request, env: Env, params: string[], url: URL, ctx: ExecutionContext) => Promise<Response>;

const VERSION_RE = /^\d+\.\d+\.\d+$/;
const FILE_RE = /^[A-Za-z0-9._-]{1,100}$/;
const CHANNEL_RE = /^[a-z0-9-]{1,20}$/;
const SHA256_RE = /^[0-9a-f]{64}$/;
const INSTALL_RE = /^[0-9a-f]{32}$/;
const JSON_TYPE = 'application/json; charset=utf-8';
const MAX_MANIFEST_BYTES = 64 * 1024;

class HttpError extends Error {
  constructor(readonly status: number, message: string, readonly headers: Record<string, string> = {}) {
    super(message);
  }
}

const json = (body: unknown, status = 200, headers: Record<string, string> = {}) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': JSON_TYPE, ...headers } });

function check(ok: unknown, message: string, status = 400): asserts ok {
  if (!ok) throw new HttpError(status, message);
}

const isVersion = (v: unknown): v is string => typeof v === 'string' && VERSION_RE.test(v);
const isFile = (f: unknown): f is string => typeof f === 'string' && FILE_RE.test(f) && !f.startsWith('.');
const isObject = (o: unknown): o is Record<string, unknown> => typeof o === 'object' && o !== null && !Array.isArray(o);
const hex = (buf: ArrayBuffer) => [...new Uint8Array(buf)].map((b) => b.toString(16).padStart(2, '0')).join('');
const compareVersions = (a: string, b: string) => {
  const [x, y] = [a, b].map((v) => v.split('.').map(Number));
  return x[0] - y[0] || x[1] - y[1] || x[2] - y[2];
};

async function listAll(env: Env, prefix: string, delimiter?: string) {
  const keys: string[] = [];
  const prefixes: string[] = [];
  let cursor: string | undefined;
  do {
    const page = await env.RELEASES.list({ prefix, delimiter, cursor });
    keys.push(...page.objects.map((o) => o.key));
    prefixes.push(...page.delimitedPrefixes);
    cursor = page.truncated ? page.cursor : undefined;
  } while (cursor);
  return { keys, prefixes };
}

async function authorize(req: Request, env: Env) {
  if (!env.PUBLISH_TOKEN) throw new HttpError(503, 'publishing is not configured');
  const given = /^Bearer\s+(\S+)\s*$/i.exec(req.headers.get('Authorization') ?? '')?.[1] ?? '';
  // Compare fixed-length digests so neither content nor length leaks through timing.
  const enc = new TextEncoder();
  const [a, b] = await Promise.all([given, env.PUBLISH_TOKEN].map((s) => crypto.subtle.digest('SHA-256', enc.encode(s))));
  if (!given || !crypto.subtle.timingSafeEqual(a, b)) throw new HttpError(401, 'unauthorized', { 'WWW-Authenticate': 'Bearer' });
}

const authed = (handler: Handler): Handler => async (req, env, params, url, ctx) => {
  await authorize(req, env);
  return handler(req, env, params, url, ctx);
};

// Crawlers, link previews and scanners follow the download buttons too; they're counted apart from people.
const BOT_RE = /bot|crawl|spider|slurp|preview|scan|headless|python|go-http|java\//i;

/**
 * Adds one to the day's count for this file: one row per day, kind (installer / portable / mac), source (site, update or
 * bot) and version. Nothing about who downloaded is kept. Runs after the response, so it never slows a download.
 */
function countDownload(req: Request, env: Env, ctx: ExecutionContext, version: string, file: string) {
  if (!env.STATS) return;
  const kind = file.endsWith('.msi') ? 'installer' : file.endsWith('.exe') ? 'portable' : file.endsWith('.zip') ? 'mac' : 'other';
  const agent = req.headers.get('User-Agent') ?? '';
  // LiteShot sends "LiteShot/<version>" when it downloads an update for itself.
  const source = agent.startsWith('LiteShot/') ? 'update' : !agent || BOT_RE.test(agent) ? 'bot' : 'site';
  const day = new Date().toISOString().slice(0, 10);
  ctx.waitUntil(
    env.STATS.prepare(
      `INSERT INTO downloads (day, kind, source, version, count) VALUES (?1, ?2, ?3, ?4, 1)
       ON CONFLICT (day, kind, source, version) DO UPDATE SET count = count + 1`,
    )
      .bind(day, kind, source, version)
      .run()
      .then(
        () => {},
        (e) => console.error('download count failed', e),
      ),
  );
}

/**
 * Counts a copy of LiteShot as in use today. Only a SHA-256 of its random install id is stored, with its version and
 * channel; not the IP address or anything else about the request. Runs after the response.
 */
function countInstall(req: Request, env: Env, ctx: ExecutionContext, channel: string) {
  const id = req.headers.get('X-LiteShot-Install')?.toLowerCase();
  const version = /^LiteShot\/(\d+\.\d+\.\d+)/.exec(req.headers.get('User-Agent') ?? '')?.[1];
  if (!env.STATS || !id || !INSTALL_RE.test(id) || !version) return;
  const stats = env.STATS;
  const day = new Date().toISOString().slice(0, 10);
  ctx.waitUntil(
    (async () => {
      const install = hex(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(id)));
      const writes = [
        stats.prepare(
          `INSERT INTO installs (install, first_day, last_day, version, channel) VALUES (?1, ?2, ?2, ?3, ?4)
           ON CONFLICT (install) DO UPDATE SET last_day = ?2, version = ?3, channel = ?4`,
        ).bind(install, day, version, channel),
        stats.prepare('INSERT OR IGNORE INTO active (day, install, version) VALUES (?1, ?2, ?3)').bind(day, install, version),
      ];
      // Now and then, drop daily rows older than 400 days.
      if (Math.random() < 0.01) writes.push(stats.prepare(`DELETE FROM active WHERE day < date('now', '-400 days')`));
      await stats.batch(writes);
    })().catch((e) => console.error('install count failed', e)),
  );
}

const root: Handler = async () => json({ name: 'LiteShot update server', ok: true });

/** The site's download buttons: the newest file of a kind on a channel, or back to the download page if none yet. */
const downloadLatest = (kind: string, channel = 'stable'): Handler => async (_req, env, _params, url) => {
  const obj = await env.RELEASES.get(`channels/${channel}.json`);
  try {
    const info = JSON.parse(((await obj?.json()) as { payload: string }).payload);
    const file = (info.files as { kind: string; name: string }[]).find((f) => f.kind === kind);
    if (file && isVersion(info.version) && isFile(file.name))
      return Response.redirect(new URL(`/v1/download/${info.version}/${file.name}`, url).toString(), 302);
  } catch {
    // No release yet, or an unreadable manifest: fall through.
  }
  return Response.redirect(new URL('/download', url).toString(), 302);
};

const latest: Handler = async (req, env, _params, url, ctx) => {
  const channel = url.searchParams.get('channel') ?? 'stable';
  check(CHANNEL_RE.test(channel), 'invalid channel');
  countInstall(req, env, ctx, channel);
  const obj = await env.RELEASES.get(`channels/${channel}.json`);
  if (!obj) return json({ error: 'no release' }, 404);
  return new Response(obj.body, { headers: { 'Content-Type': JSON_TYPE, 'Cache-Control': 'public, max-age=60' } });
};

const download: Handler = async (req, env, [version, file], _url, ctx) => {
  check(isVersion(version), 'invalid version');
  check(isFile(file), 'invalid file name');
  const key = `releases/${version}/${file}`;
  const head = req.method === 'HEAD';
  const obj = head ? await env.RELEASES.head(key) : await env.RELEASES.get(key);
  if (!obj) return json({ error: 'not found' }, 404);
  if (!head) countDownload(req, env, ctx, version, file);
  return new Response(head ? null : (obj as R2ObjectBody).body, {
    headers: {
      'Content-Length': String(obj.size),
      'Content-Type': 'application/octet-stream',
      'Content-Disposition': `attachment; filename="${file}"`,
      ETag: obj.httpEtag,
      'Cache-Control': 'public, max-age=31536000, immutable',
    },
  });
};

const uploadFile: Handler = async (req, env, [version, file]) => {
  check(isVersion(version), 'invalid version');
  check(isFile(file), 'invalid file name');
  const length = req.headers.get('Content-Length');
  check(length !== null, 'Content-Length required', 411);
  check(/^\d+$/.test(length), 'invalid Content-Length');
  // Optional: lets R2 verify the upload; the checksum is later matched against the manifest.
  const sha256 = req.headers.get('X-Content-SHA256')?.toLowerCase();
  check(sha256 === undefined || SHA256_RE.test(sha256), 'invalid X-Content-SHA256');
  const key = `releases/${version}/${file}`;
  let obj: R2Object;
  try {
    obj = await env.RELEASES.put(key, req.body ?? new Uint8Array(0), {
      httpMetadata: { contentType: 'application/octet-stream' },
      sha256,
    });
  } catch (e) {
    if (sha256 && /sha-?256|checksum|digest/i.test(String(e))) throw new HttpError(400, 'upload does not match X-Content-SHA256');
    throw e;
  }
  return json({ key, size: obj.size });
};

const putChannel: Handler = async (req, env, [channel]) => {
  check(CHANNEL_RE.test(channel), 'invalid channel');
  const body = await req.arrayBuffer();
  check(body.byteLength <= MAX_MANIFEST_BYTES, 'manifest too large', 413);
  let text: string, envelope: unknown, payload: unknown;
  try {
    text = new TextDecoder('utf-8', { fatal: true, ignoreBOM: false }).decode(body);
    envelope = JSON.parse(text);
  } catch {
    throw new HttpError(400, 'body is not valid JSON');
  }
  check(
    isObject(envelope) && typeof envelope.payload === 'string' && typeof envelope.signature === 'string' && envelope.signature,
    'body must be { "payload": string, "signature": string }',
  );
  try {
    payload = JSON.parse(envelope.payload);
  } catch {
    throw new HttpError(400, 'payload is not valid JSON');
  }
  check(isObject(payload), 'payload must be a JSON object');
  check(payload.product === 'LiteShot', 'payload.product must be "LiteShot"');
  check(isVersion(payload.version), 'invalid payload.version');
  check(payload.channel === channel, `payload.channel must be "${channel}"`);
  check(Array.isArray(payload.files) && payload.files.length > 0, 'payload.files must be a non-empty array');
  for (const f of payload.files as unknown[]) {
    check(isObject(f) && isFile(f.name), 'invalid file name in payload.files');
    check(typeof f.kind === 'string' && f.kind, `missing kind for ${f.name}`);
    check(Number.isSafeInteger(f.size) && (f.size as number) >= 0, `invalid size for ${f.name}`);
    check(typeof f.sha256 === 'string' && SHA256_RE.test(f.sha256), `invalid sha256 for ${f.name}`);
    const obj = await env.RELEASES.head(`releases/${payload.version}/${f.name}`);
    check(obj, `${f.name} has not been uploaded for ${payload.version}`);
    check(obj.size === f.size, `${f.name} is ${obj.size} bytes on the server but the manifest says ${f.size}`);
    const stored = obj.checksums.sha256;
    check(!stored || hex(stored) === f.sha256, `${f.name} on the server does not match the manifest sha256`);
  }
  await env.RELEASES.put(`channels/${channel}.json`, text, { httpMetadata: { contentType: JSON_TYPE } });
  return json({ ok: true, version: payload.version });
};

const listReleases: Handler = async (_req, env) => {
  const { prefixes } = await listAll(env, 'releases/', '/');
  const versions = prefixes.map((p) => p.slice('releases/'.length, -1)).filter(isVersion).sort(compareVersions);
  return json({ versions });
};

const deleteRelease: Handler = async (_req, env, [version]) => {
  check(isVersion(version), 'invalid version');
  const live: string[] = [];
  for (const key of (await listAll(env, 'channels/')).keys) {
    const obj = await env.RELEASES.get(key);
    try {
      const { payload } = (await obj?.json()) as { payload: string };
      if (JSON.parse(payload).version === version) live.push(key.slice('channels/'.length, -'.json'.length));
    } catch {
      // Manifests are validated on upload; skip anything unreadable.
    }
  }
  check(live.length === 0, `version ${version} is live on channel(s): ${live.join(', ')}`, 409);
  const { keys } = await listAll(env, `releases/${version}/`);
  if (keys.length === 0) return json({ error: 'not found' }, 404);
  for (let i = 0; i < keys.length; i += 1000) await env.RELEASES.delete(keys.slice(i, i + 1000));
  return json({ ok: true, version, deleted: keys.length });
};

/** Download counts: people from the site (installer, portable, Mac), LiteShot updating itself, bots, and per day. */
const stats: Handler = async (_req, env) => {
  check(env.STATS, 'download counts are not set up', 503);
  type Row = { source: string; kind: string; n: number };
  type DayRow = { day: string; kind: string; n: number };
  type VersionRow = { version: string; source: string; kind: string; n: number };
  type InstallRow = { total: number; today: number; week: number; month: number };
  type ActiveRow = { day: string; active: number; new: number };
  type InstallVersionRow = { version: string; n: number };
  const [totals, days, versions, installs, active, installVersions] = await env.STATS.batch<Row | DayRow | VersionRow | InstallRow | ActiveRow | InstallVersionRow>([
    env.STATS.prepare('SELECT source, kind, SUM(count) AS n FROM downloads GROUP BY source, kind'),
    env.STATS.prepare(`SELECT day, kind, SUM(count) AS n FROM downloads WHERE source = 'site' AND day >= date('now', '-29 days')
                       GROUP BY day, kind ORDER BY day`),
    env.STATS.prepare('SELECT version, source, kind, SUM(count) AS n FROM downloads GROUP BY version, source, kind'),
    // Copies in use: ever counted, and seen today, in the last 7 days and in the last 30.
    env.STATS.prepare(`SELECT COUNT(*) AS total,
                         COUNT(CASE WHEN last_day = date('now') THEN 1 END) AS today,
                         COUNT(CASE WHEN last_day >= date('now', '-6 days') THEN 1 END) AS week,
                         COUNT(CASE WHEN last_day >= date('now', '-29 days') THEN 1 END) AS month
                       FROM installs`),
    env.STATS.prepare(`SELECT a.day, COUNT(*) AS active, COUNT(CASE WHEN i.first_day = a.day THEN 1 END) AS new
                       FROM active a JOIN installs i ON i.install = a.install
                       WHERE a.day >= date('now', '-29 days') GROUP BY a.day ORDER BY a.day`),
    env.STATS.prepare(`SELECT version, COUNT(*) AS n FROM installs WHERE last_day >= date('now', '-6 days') GROUP BY version`),
  ]);
  const count = (rows: { source: string; kind: string; n: number }[], source: string) => {
    const of = (kind: string) => rows.filter((r) => r.source === source && r.kind === kind).reduce((n, r) => n + r.n, 0);
    const installer = of('installer'), portable = of('portable'), mac = of('mac');
    return { total: installer + portable + mac, installer, portable, mac };
  };
  const byDay = new Map<string, { day: string; installer: number; portable: number; mac: number }>();
  for (const r of days.results as DayRow[]) {
    const d = byDay.get(r.day) ?? { day: r.day, installer: 0, portable: 0, mac: 0 };
    if (r.kind === 'installer' || r.kind === 'portable' || r.kind === 'mac') d[r.kind] += r.n;
    byDay.set(r.day, d);
  }
  const versionRows = versions.results as VersionRow[];
  const byVersion = [...new Set(versionRows.map((r) => r.version))].sort(compareVersions).reverse().map((version) => {
    const rows = versionRows.filter((r) => r.version === version);
    return { version, downloads: count(rows, 'site'), updates: count(rows, 'update').total };
  });
  return json({
    downloads: count(totals.results as Row[], 'site'),
    updates: count(totals.results as Row[], 'update'),
    bots: count(totals.results as Row[], 'bot').total,
    last30Days: [...byDay.values()],
    versions: byVersion,
    installs: {
      ...(installs.results as InstallRow[])[0],
      last30Days: active.results as ActiveRow[],
      // Copies seen in the last 7 days, by the version they run.
      versions: (installVersions.results as InstallVersionRow[]).sort((a, b) => compareVersions(b.version, a.version)),
    },
  }, 200, { 'Cache-Control': 'no-store' });
};

const routes: [RegExp, Record<string, Handler>][] = [
  [/^\/v1$/, { GET: root }],
  [/^\/download\/installer$/, { GET: downloadLatest('msi') }],
  [/^\/download\/portable$/, { GET: downloadLatest('portable') }],
  [/^\/download\/mac$/, { GET: downloadLatest('mac', 'mac') }],
  [/^\/v1\/latest$/, { GET: latest }],
  [/^\/v1\/download\/([^/]+)\/([^/]+)$/, { GET: download, HEAD: download }],
  [/^\/v1\/releases$/, { GET: authed(listReleases) }],
  [/^\/v1\/releases\/([^/]+)$/, { DELETE: authed(deleteRelease) }],
  [/^\/v1\/releases\/([^/]+)\/([^/]+)$/, { PUT: authed(uploadFile) }],
  [/^\/v1\/channels\/([^/]+)$/, { PUT: authed(putChannel) }],
  [/^\/v1\/stats$/, { GET: authed(stats) }],
];

/** The site's home. */
const HOME = 'securescreenshot.com';
/** LiteShot's old domain: its pages move to HOME for good, but it keeps answering /v1/ for copies that check it. */
const OLD_HOSTS = new Set(['liteshot.app', 'www.liteshot.app']);

/** Where a request belongs if not here: the old domain's pages and www go to HOME, same path and query. */
function movedTo(url: URL): string | null {
  const old = OLD_HOSTS.has(url.hostname);
  if (!old && url.hostname !== `www.${HOME}`) return null;
  if (old && url.pathname.startsWith('/v1/')) return null;
  return `https://${HOME}${url.pathname}${url.search}`;
}

/** The site's own files, as its pages link them: stamped with ?v=<hash> by tools/stamp.mjs on every deploy. */
const STAMPED = /^\/(?:img\/[\w./-]+|icons\.svg|styles\.css|app\.js|boot\.js|downloads\.js)$/;

/** A stamped file can't change under its address, so browsers may keep it for a year; unstamped ones keep the
 * asset defaults (and /img's week from _headers). */
function versioned(url: URL, asset: Response): Response {
  if (!(asset.ok || asset.status === 304) || !/^[0-9a-f]{8}$/.test(url.searchParams.get('v') ?? '') || !STAMPED.test(url.pathname)) return asset;
  const res = new Response(asset.body, asset);
  res.headers.set('Cache-Control', 'public, max-age=31536000, immutable');
  return res;
}

/** Pages go out marked no-transform, so Cloudflare adds nothing to them. Its Web Analytics would add a script that
 * every page's Content-Security-Policy refuses, which browsers then log as an error (and PageSpeed counts against
 * the site). no-transform also stops Cloudflare compressing them, so they're compressed here instead: the runtime
 * encodes the body to match the Content-Encoding it's given. */
function page(req: Request, asset: Response, status = asset.status): Response {
  const res = new Response(asset.body, { status, statusText: status === asset.status ? asset.statusText : '', headers: asset.headers });
  if (!(res.headers.get('Content-Type') ?? '').startsWith('text/html')) return res;
  res.headers.set('Cache-Control', 'public, max-age=0, must-revalidate, no-transform');
  res.headers.append('Vary', 'Accept-Encoding');
  const accept = req.headers.get('Accept-Encoding') ?? '';
  const encoding = /\bbr\b/.test(accept) ? 'br' : /\bgzip\b/.test(accept) ? 'gzip' : null;
  res.headers.delete('Content-Encoding');
  if (encoding && asset.body && status !== 304) {
    res.headers.set('Content-Encoding', encoding);
    res.headers.delete('Content-Length');
  }
  return res;
}

export default {
  async fetch(req, env, ctx): Promise<Response> {
    const url = new URL(req.url);
    const moved = movedTo(url);
    if (moved) return Response.redirect(moved, 301);
    try {
      for (const [pattern, methods] of routes) {
        const match = pattern.exec(url.pathname);
        if (!match) continue;
        const handler = methods[req.method] ?? (req.method === 'HEAD' ? methods.GET : undefined);
        if (!handler) {
          const allow = Object.keys(methods).concat(methods.GET && !methods.HEAD ? ['HEAD'] : []);
          return json({ error: 'method not allowed' }, 405, { Allow: allow.join(', ') });
        }
        return await handler(req, env, match.slice(1), url, ctx);
      }
      if (url.pathname.startsWith('/v1/')) return json({ error: 'not found' }, 404);
      // The website.
      const asset = await env.ASSETS.fetch(req);
      if (asset.status !== 404) return page(req, versioned(url, asset));
      return page(req, await env.ASSETS.fetch(new Request(new URL('/404.html', url))), 404);
    } catch (e) {
      if (e instanceof HttpError) return json({ error: e.message }, e.status, e.headers);
      console.error(e);
      return json({ error: 'internal error' }, 500);
    }
  },
} satisfies ExportedHandler<Env>;

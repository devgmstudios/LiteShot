// Stamps the site's own files in its pages with a version: /styles.css becomes /styles.css?v=<8 hex of its sha256>.
// The worker lets browsers keep a stamped file for a year (it can never change under that address), so the stamp
// has to follow the file: `npm run deploy` runs this first. `node tools/stamp.mjs --check` only reports stale
// stamps and exits 1 if there are any; the smoke test runs it that way.
//
// Only paths written as /img/…, /icons.svg, /styles.css and the page scripts, in quotes or a srcset, are stamped;
// full https:// addresses (share images, structured data) are left alone, since other sites keep those.
import { readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';

const pub = fileURLToPath(new URL('../public/', import.meta.url));
const check = process.argv.includes('--check');
const ASSET = /(?<=["\s,])(\/(?:img\/[\w./-]+|icons\.svg|styles\.css|app\.js|boot\.js|downloads\.js))(\?v=[0-9a-f]{8})?(?=[#"\s,])/g;

// Text files are hashed with LF line ends, so a checkout that turned them into CRLF gets the same stamps.
const hashes = new Map();
const hashOf = (path) => {
  if (!hashes.has(path)) {
    let bytes = readFileSync(join(pub, path));
    if (/\.(css|js|svg)$/.test(path)) bytes = Buffer.from(bytes.toString('utf8').replace(/\r\n/g, '\n'));
    hashes.set(path, createHash('sha256').update(bytes).digest('hex').slice(0, 8));
  }
  return hashes.get(path);
};

let stale = 0;
// Pages in folders too (guides/…).
for (const page of readdirSync(pub, { recursive: true }).filter((f) => f.endsWith('.html'))) {
  const before = readFileSync(join(pub, page), 'utf8');
  const after = before.replace(ASSET, (_, path) => `${path}?v=${hashOf(path)}`);
  if (after === before) continue;
  stale++;
  if (check) console.log(`stale stamps in ${page}`);
  else writeFileSync(join(pub, page), after), console.log(`stamped ${page}`);
}
if (check && stale) {
  console.log('Run `node tools/stamp.mjs` (npm run deploy does it).');
  process.exit(1);
}

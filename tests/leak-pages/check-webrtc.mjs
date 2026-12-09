// PV-03 (RF-ESC-06): webrtc.html must report "no leak" with the uniform profile, and a leak without it
// (which proves the page really detects WebRTC).
// Usage: NODE_PATH=$(npm root -g) node tests/leak-pages/check-webrtc.mjs  (needs Playwright; offline)
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
const require = createRequire(import.meta.url);
const { chromium } = require('playwright');
const fs = require('fs');
const http = require('http');
const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '..', '..');
const html = fs.readFileSync(path.join(here, 'webrtc.html'));
const server = http.createServer((_, res) => { res.writeHead(200, { 'content-type': 'text/html' }); res.end(html); });
await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
const url = `http://127.0.0.1:${server.address().port}/`;

const profile = JSON.parse(fs.readFileSync(root + '/src/Ciron.Shield/Fingerprint/profiles/android-v1.json', 'utf8').replaceAll('{chromeMajor}', '140'));
profile.userAgent = profile.userAgentTemplate.replace('{chromeMajor}', '140');
const script = fs.readFileSync(root + '/src/Ciron.Shield/Fingerprint/uniform.js', 'utf8')
  .replace('/*__CIRON_PROFILE__*/null', JSON.stringify(profile))
  .replace('/*__CIRON_SEED__*/0', '5');

const browser = await chromium.launch();
async function run(withShield) {
  const context = await browser.newContext();
  if (withShield) { await context.addInitScript(script); }
  const page = await context.newPage();
  await page.goto(url);
  await page.waitForFunction(() => window.__cironWebRtc !== undefined, null, { timeout: 15000 });
  const result = await page.evaluate(() => window.__cironWebRtc);
  await context.close();
  return result;
}

const shielded = await run(true);
const bare = await run(false);
console.log('con Escudo:', JSON.stringify(shielded));
console.log('sin Escudo:', JSON.stringify({ leak: bare.leak, apis: bare.apis }));
const ok = shielded.leak === false && shielded.candidates.length === 0 && bare.leak === true;
console.log(ok ? 'PV-03 OK' : 'PV-03 FALLA');
process.exitCode = ok ? 0 : 1;
await browser.close();
server.close();

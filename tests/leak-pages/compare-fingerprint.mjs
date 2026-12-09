// Fase 0 check for PV-06/PV-07 (P0.4): loads fingerprint.html in two very different emulated
// "devices" with uniform.js injected at document start, and compares what the page sees.
// Usage: node tests/leak-pages/compare-fingerprint.mjs [chromeMajor]
// Needs Playwright with Chromium. Runs fully offline: the page is served from 127.0.0.1.
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import path from 'node:path';
import http from 'node:http';
import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);
const { chromium } = require('playwright');
const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '..', '..');

function buildScript(chromeMajor, seed) {
  // Same substitution as UniformProfile.BuildScript in Ciron.Shield.
  const profile = JSON.parse(readFileSync(path.join(root, 'src/Ciron.Shield/Fingerprint/profiles/android-v1.json'), 'utf8').replaceAll('{chromeMajor}', '140'));
  profile.userAgent = profile.userAgentTemplate.replace('{chromeMajor}', String(chromeMajor));
  delete profile.userAgentTemplate;
  delete profile.description;
  const profileJson = JSON.stringify(profile);
  // The worker patch gets the same profile and seed and is embedded as a JS string, exactly as
  // UniformProfile.BuildScript does, so Web Workers are covered by PV-06 too.
  const workerSource = readFileSync(path.join(root, 'src/Ciron.Shield/Fingerprint/uniform-worker.js'), 'utf8')
    .replace('/*__CIRON_PROFILE__*/null', profileJson)
    .replace('/*__CIRON_SEED__*/0', String(seed));
  return readFileSync(path.join(root, 'src/Ciron.Shield/Fingerprint/uniform.js'), 'utf8')
    .replace('/*__CIRON_PROFILE__*/null', profileJson)
    .replace('/*__CIRON_SEED__*/0', String(seed))
    .replace('/*__CIRON_WORKER__*/""', JSON.stringify(workerSource));
}

const devices = [
  { name: 'A (Bogotá, en-US, 375 px, dpr 3)', viewport: { width: 375, height: 812 }, deviceScaleFactor: 3, locale: 'en-US', timezoneId: 'America/Bogota', userAgent: 'Mozilla/5.0 (Linux; Android 14; SM-S911B) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Mobile Safari/537.36', seed: 11 },
  { name: 'B (Madrid, es-ES, 390 px, dpr 2)', viewport: { width: 390, height: 844 }, deviceScaleFactor: 2, locale: 'es-ES', timezoneId: 'Europe/Madrid', userAgent: 'Mozilla/5.0 (Linux; Android 9; Moto G7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Mobile Safari/537.36', seed: 99 },
];

const chromeMajor = Number(process.argv[2] || 140);
const page = readFileSync(path.join(here, 'fingerprint.html'));
const server = http.createServer((req, res) => { res.writeHead(200, { 'content-type': 'text/html; charset=utf-8' }); res.end(page); });
await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
const url = `http://127.0.0.1:${server.address().port}/fingerprint.html`;
const browser = await chromium.launch();
const results = [];
for (const d of devices) {
  const context = await browser.newContext({ viewport: d.viewport, deviceScaleFactor: d.deviceScaleFactor, locale: d.locale, timezoneId: d.timezoneId, userAgent: d.userAgent, isMobile: true, hasTouch: true });
  await context.addInitScript(buildScript(chromeMajor, d.seed));
  const tab = await context.newPage();
  await tab.goto(url);
  await tab.waitForFunction(() => window.__cironFingerprint, null, { timeout: 15000 });
  results.push({ device: d.name, report: await tab.evaluate(() => window.__cironFingerprint) });
  await context.close();
}
await browser.close();
server.close();

const [a, b] = results;
const diffs = [];
function compare(x, y, where) {
  if (typeof x !== 'object' || x === null || typeof y !== 'object' || y === null) {
    if (JSON.stringify(x) !== JSON.stringify(y)) { diffs.push({ where, a: x, b: y }); }
    return;
  }
  for (const k of new Set([...Object.keys(x), ...Object.keys(y)])) { compare(x[k], y[k], where ? where + '.' + k : k); }
}
compare(a.report.stable, b.report.stable, 'stable');
console.log(JSON.stringify({ devices: results.map((r) => r.device), stableA: a.report.stable, framesMatchTop: results.map((r) => r.report.framesMatchTop), noiseA: a.report.noise, noiseB: b.report.noise, stableDifferences: diffs }, null, 2));
process.exitCode = diffs.length === 0 ? 0 : 1;

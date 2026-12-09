// RF-EXT-05..07, PV-15: runs the real extension runtime (tools/Ciron.ExtensionHost) next to a
// desktop Chromium and drives the five sample extensions plus two hostile test extensions through
// the same scripts Ciron injects on Android: uniform.js first, then the extension scripts.
// Usage: dotnet build tools/Ciron.ExtensionHost && NODE_PATH=$(npm root -g) node tests/leak-pages/check-extensions.mjs
import { createRequire } from 'node:module';
import { readFileSync, existsSync } from 'node:fs';
import { spawn } from 'node:child_process';
import readline from 'node:readline';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
const require = createRequire(import.meta.url);
const { chromium } = require('playwright');
const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '..', '..');

// ---------------------------------------------------------------- the extension host process
const samples = ['lectura-plus', 'notas', 'sin-avisos-cookies', 'traductor-prueba', 'tema-sitio'].map((n) => path.join(root, 'samples/extensions', n));
const hostile = ['intrusa', 'bucle'].map((n) => path.join(here, 'extensions', n));
const dll = ['Release', 'Debug'].map((c) => path.join(root, `tools/Ciron.ExtensionHost/bin/${c}/net10.0/ciron-ext.dll`)).find(existsSync);
if (!dll) { console.error('Build tools/Ciron.ExtensionHost first.'); process.exit(1); }
const host = spawn('dotnet', [dll, 'serve', ...samples, ...hostile], { stdio: ['pipe', 'pipe', 'inherit'] });
const waiting = new Map();
let seq = 0;
readline.createInterface({ input: host.stdout }).on('line', (line) => {
  const reply = JSON.parse(line);
  const resolve = waiting.get(reply.seq);
  waiting.delete(reply.seq);
  if (resolve) { resolve(reply); }
});
host.on('exit', (code) => { if (code) { console.error('extension host exited with ' + code); process.exit(1); } });
function rpc(cmd, args = {}) {
  return new Promise((resolve, reject) => {
    const id = ++seq;
    waiting.set(id, (reply) => (reply.error ? reject(new Error(cmd + ': ' + reply.error)) : resolve(reply)));
    host.stdin.write(JSON.stringify({ seq: id, cmd, ...args }) + '\n');
  });
}

// ---------------------------------------------------------------- the browser, set up like Ciron
function uniformScript() {
  const profile = JSON.parse(readFileSync(path.join(root, 'src/Ciron.Shield/Fingerprint/profiles/android-v1.json'), 'utf8').replaceAll('{chromeMajor}', '140'));
  profile.userAgent = profile.userAgentTemplate.replace('{chromeMajor}', '140');
  delete profile.userAgentTemplate;
  delete profile.description;
  return {
    profile,
    script: readFileSync(path.join(root, 'src/Ciron.Shield/Fingerprint/uniform.js'), 'utf8')
      .replace('/*__CIRON_PROFILE__*/null', JSON.stringify(profile)).replace('/*__CIRON_SEED__*/0', '7'),
  };
}
const uniform = uniformScript();

const pages = {
  'https://sitio.example/': `<!doctype html><html><head><title>Sitio</title>
    <script>window.vistoPorElSitio = { nucleos: navigator.hardwareConcurrency, plataforma: navigator.platform, memoria: navigator.deviceMemory,
      idioma: navigator.language, ancho: screen.width, alto: screen.height, zona: new Date(2026, 0, 1).getTimezoneOffset(),
      puente: typeof window.__cironExtensions, ciron: typeof window.ciron, chrome: typeof window.chrome,
      ocultos: Object.getOwnPropertyNames(window).filter(function (n) { return n.indexOf('__c') === 0 && n !== '__cironTestHost'; }) };</script>
    </head><body><h1>Sitio de prueba</h1><p id="texto">hola mundo</p>
    <div id="onetrust-banner-sdk">Aceptar cookies</div><div class="cookie-banner">Más cookies</div>
    <script src="https://cdn.cookielaw.org/consent.js"></script><script src="https://sitio.example/app.js"></script>
    <script>window.despues = { nucleos: navigator.hardwareConcurrency, plataforma: navigator.platform, memoria: navigator.deviceMemory, idioma: navigator.language,
      ancho: screen.width, alto: screen.height, zona: new Date(2026, 0, 1).getTimezoneOffset(), global: typeof window.intrusaGlobal, suelta: typeof window.intrusaSuelta,
      esteThis: typeof window.intrusaThis, fetch: String(window.fetch).indexOf('native code') >= 0, hojas: document.adoptedStyleSheets.length };</script>
    </body></html>`,
  'https://sitio.example/bucle': '<!doctype html><html><head><title>Bucle</title></head><body><p>bucle</p></body></html>',
  'https://otro.example/': '<!doctype html><html><head><title>Otro</title></head><body><article><p>Texto largo de otro sitio.</p></article></body></html>',
};
const blocked = [];
const reached = [];

const browser = await chromium.launch();
const context = await browser.newContext({ viewport: { width: 400, height: 800 } });
await context.route('**/*', async (route) => {
  const request = route.request();
  const url = request.url();
  const frame = request.frame();
  const main = request.isNavigationRequest() && frame === frame.page().mainFrame();
  const verdict = await rpc('check', { url, main, page: main ? undefined : frame.page().url() });
  if (verdict.action !== 'None') { blocked.push(url); await route.abort('blockedbyclient'); return; }
  reached.push(url);
  if (pages[url]) { await route.fulfill({ contentType: 'text/html; charset=utf-8', body: pages[url] }); return; }
  await route.fulfill({ contentType: 'text/javascript', body: '/* test resource */' });
});

let tabs = 0;
async function openTab({ withUniform = true } = {}) {
  const tab = 't' + (++tabs);
  const page = await context.newPage();
  page.on('pageerror', (e) => failures.push(`page error in ${tab}: ${e.message}`));
  await page.exposeBinding('__cironTestHost', async ({ frame }, body) => {
    const address = frame.url();
    const origin = address.startsWith('http') ? new URL(address).origin : 'null';
    return (await rpc('message', { tab, body, origin, main: frame === page.mainFrame() })).reply;
  });
  page.tab = tab;
  page.refreshScripts = async () => {
    const { scripts, bridge } = await rpc('scripts', { tab });
    // Stand-in for the native message object the Android engine adds to every page.
    const shim = `window[${JSON.stringify(bridge)}] = { onmessage: null, postMessage: function (body) { var self = this; var send = window.__cironTestHost;
      send(body).then(function (reply) { if (reply !== null && self.onmessage) { self.onmessage({ data: reply }); } }); } };`;
    page.pendingScripts = [withUniform ? uniform.script : '', shim, ...scripts];
  };
  await page.refreshScripts();
  return page;
}
// Playwright cannot remove init scripts, so every visit uses a fresh page with the scripts current at that moment.
async function visit(url, options) {
  const page = await openTab(options);
  for (const script of page.pendingScripts) { if (script) { await page.addInitScript(script); } }
  await page.goto(url);
  return page;
}
async function openPopup(ext, opener) {
  const page = await openTab();
  const popup = await rpc('popup', { ext, tab: page.tab, openerTab: opener?.tab, page: opener?.url(), title: opener ? await opener.title() : undefined });
  await page.refreshScripts();
  for (const script of page.pendingScripts) { if (script) { await page.addInitScript(script); } }
  await page.goto('about:blank');
  await page.setContent(popup.html);
  return page;
}

const failures = [];
function check(condition, text) { if (!condition) { failures.push(text); } }
const { ids } = await rpc('extensions');

// ---------------------------------------------------------------- 1. isolation (RF-EXT-05, PV-15)
{
  const clean = await visit('https://otro.example/');
  const reference = await clean.evaluate(() => ({ nucleos: navigator.hardwareConcurrency, plataforma: navigator.platform, memoria: navigator.deviceMemory,
    idioma: navigator.language, ancho: screen.width, alto: screen.height, zona: new Date(2026, 0, 1).getTimezoneOffset() }));
  check(reference.nucleos === uniform.profile.hardwareConcurrency, `uniform profile not applied: ${reference.nucleos}`);

  const page = await visit('https://sitio.example/');
  const seen = await page.evaluate(() => window.vistoPorElSitio);
  const after = await page.evaluate(() => window.despues);
  const report = JSON.parse(await page.evaluate(() => document.documentElement.getAttribute('data-intrusa')));
  for (const key of Object.keys(reference)) {
    check(seen[key] === reference[key], `site saw a changed ${key} at start: ${seen[key]} (expected ${reference[key]})`);
    check(after[key] === reference[key], `site saw a changed ${key} later: ${after[key]} (expected ${reference[key]})`);
  }
  check(report.antes === reference.nucleos, `extension ran before the uniform profile or saw a real value: ${report.antes}`);
  check(report.plataformaAntes === reference.plataforma, 'extension saw a platform other than the uniform one');
  check(report.despues === 64, `extension does not see its own change: ${report.despues}`);
  check(report.mio === 'visible|visible|true|true', `extension scope is not its own: ${report.mio}`);
  check(report.ciron === true, 'ciron/chrome objects missing in the content script');
  check(report.puente === 'undefined', 'the native bridge object is reachable from a content script');
  check(report.esNavigator === true, 'navigator is not a Navigator for the extension');
  for (const name of ['prototipo', 'reflect', 'pantallaPrototipo', 'fecha']) {
    check(report.intentos[name] === 'rechazado', `"${name}" should have been refused: ${report.intentos[name]}`);
  }
  check(seen.puente === 'undefined' && seen.ciron === 'undefined', `page can reach extension objects: ${JSON.stringify(seen)}`);
  check(seen.ocultos.length === 0, `hand-off left on the page: ${seen.ocultos}`);
  check(after.global === 'undefined' && after.suelta === 'undefined' && after.esteThis === 'undefined', `extension globals leaked to the page: ${JSON.stringify(after)}`);
  check(after.fetch === true, 'the page got the fetch replaced by the extension');
  await clean.close();
  await page.close();
}

// ---------------------------------------------------------------- 2. bridge checks every message
{
  const { scripts } = await rpc('scripts', { tab: 'x1' });
  const intrusa = scripts.find((s) => s.includes('Intrusa (prueba)'));
  const token = intrusa.match(/R\.connect\("([0-9a-f]+)"\)/)[1];
  const ask = async (extra) => JSON.parse((await rpc('message', { tab: 'x1', body: JSON.stringify({ t: token, id: 1, op: 'storage.get', a: null }), origin: 'https://sitio.example', main: true, ...extra })).reply);
  check((await ask({})).e === 'storage permission is missing', 'storage without the permission was not refused');
  check((await ask({ origin: 'https://otro.example' })).e === 'not allowed', 'a message from a site the extension cannot act on was accepted');
  check((await ask({ main: false })).e === 'not allowed', 'a message from a subframe was accepted');
  const forged = JSON.parse((await rpc('message', { tab: 'x1', body: JSON.stringify({ t: 'ffff', id: 2, op: 'storage.get', a: null }), origin: 'https://sitio.example', main: true })).reply);
  check(forged.ok === false, 'a message with an unknown token was accepted');
  check((await rpc('message', { tab: 'x1', body: 'no es json', origin: 'https://sitio.example', main: true })).reply === null, 'garbage got an answer');
}

// ---------------------------------------------------------------- 3. Sin avisos de cookies (rules + styles)
{
  const page = await visit('https://sitio.example/');
  check(blocked.some((u) => u.startsWith('https://cdn.cookielaw.org/')), 'the consent service was not blocked');
  check(reached.includes('https://sitio.example/app.js'), 'the site\'s own script was blocked');
  const shown = await page.evaluate(() => ['#onetrust-banner-sdk', '.cookie-banner'].map((s) => getComputedStyle(document.querySelector(s)).display));
  check(shown.every((d) => d === 'none'), `cookie notices still visible: ${shown}`);
  check((await rpc('check', { url: 'https://quantcast.com/choice/abc.js', main: false, page: 'https://sitio.example/' })).action === 'Block', 'urlFilter rule did not match');
  check((await rpc('check', { url: 'https://sitio.example/cookieconsent.min.js', main: false, page: 'https://sitio.example/' })).action === 'Block', 'anchored urlFilter did not match');
  check((await rpc('check', { url: 'https://sitio.example/', main: true })).action === 'None', 'a page load was blocked by resource rules');
  await page.close();
}

// ---------------------------------------------------------------- 4. Traductor local de prueba (content script <-> background)
{
  const page = await visit('https://sitio.example/');
  await page.evaluate(() => { const r = document.createRange(); r.selectNodeContents(document.getElementById('texto')); const s = getSelection(); s.removeAllRanges(); s.addRange(r); });
  await page.waitForSelector('.ciron-traductor-boton', { timeout: 5000 });
  await page.click('.ciron-traductor-boton');
  await page.waitForSelector('.ciron-traductor-burbuja', { timeout: 5000 });
  const text = await page.textContent('.ciron-traductor-burbuja');
  check(text.startsWith('hello world'), `translation: ${text}`);
  await page.close();
}

// ---------------------------------------------------------------- 5. Notas (menu, background, storage, popup)
{
  const page = await visit('https://sitio.example/');
  const withSelection = (await rpc('menus', { page: page.url(), selection: true })).items.filter((i) => i.ext === ids.notas);
  const withoutSelection = (await rpc('menus', { page: page.url(), selection: false })).items.filter((i) => i.ext === ids.notas);
  check(withSelection.length === 2 && withoutSelection.length === 1, `menu entries: ${withSelection.length}/${withoutSelection.length}`);
  await rpc('click', { ext: ids.notas, id: 'seleccion', tab: page.tab, page: page.url(), selection: 'texto elegido en la página' });
  const popup = await openPopup(ids.notas, page);
  await popup.waitForSelector('#lista li', { timeout: 5000 });
  check((await popup.textContent('#lista li p')) === 'texto elegido en la página', 'the selection was not saved as a note');
  check((await popup.textContent('#lista li small')).includes('https://sitio.example/'), 'the note lost its source');
  await popup.fill('#texto', 'nota escrita a mano');
  await popup.click('button[type="submit"]');
  await popup.waitForFunction(() => document.querySelectorAll('#lista li').length === 2, null, { timeout: 5000 });
  await popup.click('#lista li:first-child button');
  await popup.waitForFunction(() => document.querySelectorAll('#lista li').length === 1, null, { timeout: 5000 });
  const stored = JSON.parse((await rpc('storage', { ext: ids.notas })).data.notas);
  check(stored.length === 1 && stored[0].texto === 'texto elegido en la página', `stored notes: ${JSON.stringify(stored)}`);
  // The popup page can load nothing from the network.
  const leaked = await popup.evaluate(() => fetch('https://sitio.example/app.js').then(() => 'loaded', () => 'refused'));
  check(leaked === 'refused', 'a popup could load from the network');
  await popup.close();
  await page.close();
}

// ---------------------------------------------------------------- 6. Tema de sitio (popup knows its page, per-site storage)
{
  const page = await visit('https://sitio.example/');
  const popup = await openPopup(ids['tema-sitio'], page);
  await popup.waitForSelector('#opciones:not([hidden])', { timeout: 5000 });
  check((await popup.textContent('#sitio')).includes('sitio.example'), 'the popup does not know the page it was opened from');
  await popup.check('input[value="oscuro"]');
  await popup.waitForFunction(() => document.getElementById('estado').textContent.length > 0, null, { timeout: 5000 });
  await popup.close();
  await page.close();
  const themed = await visit('https://sitio.example/');
  await themed.waitForFunction(() => document.adoptedStyleSheets.some((s) => Array.from(s.cssRules).some((r) => r.cssText.includes('rgb(18, 18, 20)'))), null, { timeout: 5000 });
  const other = await visit('https://otro.example/');
  await other.waitForLoadState('load');
  check(!(await other.evaluate(() => document.adoptedStyleSheets.some((s) => Array.from(s.cssRules).some((r) => r.cssText.includes('rgb(18, 18, 20)'))))), 'the theme was applied to another site');
  await themed.close();
  await other.close();
}

// ---------------------------------------------------------------- 7. Lectura plus (popup settings, content script, "only when I activate it")
{
  const popup = await openPopup(ids['lectura-plus'], null);
  await popup.check('#activo');
  await popup.selectOption('#tema', 'sepia');
  await popup.waitForFunction(() => document.getElementById('estado').textContent.length > 0, null, { timeout: 5000 });
  await popup.close();
  const page = await visit('https://otro.example/');
  await page.waitForFunction(() => document.documentElement.getAttribute('data-lectura-plus') === 'sepia', null, { timeout: 5000 });
  await page.close();

  await rpc('access', { ext: ids['lectura-plus'], mode: 'OnClick', sites: [] });
  const waitingTab = await visit('https://otro.example/');
  await waitingTab.waitForLoadState('load');
  check((await waitingTab.evaluate(() => document.documentElement.getAttribute('data-lectura-plus'))) === null, 'the extension ran without being activated');
  const actions = (await rpc('actions', { tab: waitingTab.tab, page: waitingTab.url() })).items.find((a) => a.ext === ids['lectura-plus']);
  check(actions && actions.activate === true, 'no "activate on this page" offered');
  await waitingTab.close();
  // Activation is per tab: the same tab id gets the scripts on its next load.
  const activated = await openTab();
  check((await rpc('activate', { ext: ids['lectura-plus'], tab: activated.tab, page: 'https://otro.example/' })).ok, 'activation refused');
  await activated.refreshScripts();
  for (const script of activated.pendingScripts) { if (script) { await activated.addInitScript(script); } }
  await activated.goto('https://otro.example/');
  await activated.waitForFunction(() => document.documentElement.getAttribute('data-lectura-plus') === 'sepia', null, { timeout: 5000 });
  await activated.close();
  await rpc('access', { ext: ids['lectura-plus'], mode: 'Requested', sites: [] });
}

// ---------------------------------------------------------------- 8. An endless loop suspends the extension (RF-EXT-06)
{
  const page = await visit('https://sitio.example/bucle');
  await page.waitForFunction(() => document.documentElement.hasAttribute('data-bucle-2'), null, { timeout: 20000 });
  const first = await page.evaluate(() => document.documentElement.getAttribute('data-bucle-1'));
  check(first === 'vivo', `background did not answer before the loop: ${first}`);
  // The host records the suspension asynchronously once the time budget is spent; poll for it
  // instead of reading once (avoids a race on slow or fast CI runners).
  let suspended = [];
  for (const deadline = Date.now() + 15000; Date.now() < deadline; ) {
    suspended = (await rpc('suspensions')).items;
    if (suspended.some((s) => s.ext === ids.bucle && s.reason === 'time')) { break; }
    await new Promise((r) => setTimeout(r, 250));
  }
  check(suspended.some((s) => s.ext === ids.bucle && s.reason === 'time'), `not suspended: ${JSON.stringify(suspended)}`);
  const { scripts } = await rpc('scripts', { tab: 'x2' });
  check(!scripts.some((s) => s.includes('Bucle (prueba)')), 'a suspended extension still injects scripts');
  await page.close();
}

await browser.close();
host.stdin.end();
if (failures.length) { console.error('Extensions (RF-EXT-05..07, PV-15): FAIL\n' + failures.join('\n')); process.exit(1); }
console.log('Extensions (RF-EXT-05..07, PV-15): OK — isolation, bridge, 5 sample extensions, suspension');

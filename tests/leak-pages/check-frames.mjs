// PV-03 / PV-06 check (Fase 0): frames created in any way must not expose WebRTC or real values.
// Usage: NODE_PATH=$(npm root -g) node tests/leak-pages/check-frames.mjs  (needs Playwright; offline)
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
const require = createRequire(import.meta.url);
const { chromium } = require('playwright');
const fs = require('fs'); const http=require('http');
const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const srv = http.createServer((q,r)=>{r.writeHead(200,{'content-type':'text/html'});r.end('<p>x</p><iframe></iframe><script>window.__parser = typeof window[0].RTCPeerConnection + "/" + window[0].navigator.hardwareConcurrency;</script>')}); await new Promise(r=>srv.listen(0,'127.0.0.1',r));
const b = await chromium.launch();
const c = await b.newContext({isMobile:true, timezoneId:'America/Bogota', locale:'en-US'});
const profile = JSON.parse(fs.readFileSync(root + '/src/Ciron.Shield/Fingerprint/profiles/android-v1.json','utf8').replaceAll('{chromeMajor}', '140'));
profile.userAgent = profile.userAgentTemplate.replace('{chromeMajor}','158');
await c.addInitScript(fs.readFileSync(root + '/src/Ciron.Shield/Fingerprint/uniform.js','utf8').replace('/*__CIRON_PROFILE__*/null', JSON.stringify(profile)).replace('/*__CIRON_SEED__*/0','5'));
const p = await c.newPage(); p.on('pageerror', e => console.log('pageerror', e.message));
await p.goto(`http://127.0.0.1:${srv.address().port}/`);
const result = await p.evaluate(() => {
  const out = {};
  const f1 = document.createElement('iframe'); document.body.appendChild(f1);
  out.appendChild = typeof window[1].RTCPeerConnection + '/' + window[1].navigator.hardwareConcurrency;
  const f2 = document.createElement('iframe'); f2.setAttribute('sandbox','allow-same-origin'); document.body.append(f2);
  out.sandbox = typeof window[2].RTCPeerConnection;
  const d = document.createElement('div'); document.body.appendChild(d); d.innerHTML = '<span><iframe></iframe></span>';
  out.innerHTML = typeof window[3].RTCPeerConnection;
  d.insertAdjacentHTML('beforeend','<iframe></iframe>');
  out.adjacent = typeof window[4].RTCPeerConnection;
  out.nested = (() => { const n = window[1].document.createElement('iframe'); window[1].document.body.appendChild(n); return typeof window[1][0].RTCPeerConnection; })();
  out.dtfCtor = new (Intl.DateTimeFormat.prototype.constructor)().resolvedOptions().timeZone;
  out.connection = typeof navigator.connection;
  out.symbol = window[Symbol.for('ciron.uniform')];
  out.parser = window.__parser;
  return out;
});
console.log(result);
const expected = { appendChild: 'undefined/4', sandbox: 'undefined', innerHTML: 'undefined', adjacent: 'undefined', nested: 'undefined', dtfCtor: 'UTC', connection: 'undefined', parser: 'undefined/4' };
process.exitCode = Object.entries(expected).every(([k, v]) => result[k] === v) ? 0 : 1;
await b.close(); srv.close();

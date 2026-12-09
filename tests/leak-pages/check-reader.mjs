// RF-NAV-07: the reader-mode extraction script keeps the article and drops menus, ads and forms,
// and it does not change the page. The script is read from ReaderPage.cs, so this checks the real one.
// Usage: NODE_PATH=$(npm root -g) node tests/leak-pages/check-reader.mjs  (needs Playwright; offline)
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
const require = createRequire(import.meta.url);
const { chromium } = require('playwright');
const fs = require('fs');
const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '..', '..');

const source = fs.readFileSync(path.join(root, 'src/Ciron.Core/Navigation/ReaderPage.cs'), 'utf8');
const match = source.match(/ExtractionScript = """\r?\n([\s\S]*?)\r?\n\s*""";/);
if (!match) { console.error('ExtractionScript not found in ReaderPage.cs'); process.exit(1); }

const browser = await chromium.launch();
const page = await browser.newPage();
await page.setContent(fs.readFileSync(path.join(here, 'articulo.html'), 'utf8'));
const before = await page.content();
const result = await page.evaluate(match[1]);
const after = await page.content();
await browser.close();

const text = result.blocks.map((b) => b.x).join('\n');
const failures = [];
if (result.title !== 'El río Cali recupera sus aves') failures.push(`title: ${result.title}`);
for (const wanted of ['cuarenta especies', 'jornadas de limpieza', 'Volvieron las garzas', 'Garza real', 'resultado es frágil']) {
  if (!text.includes(wanted)) failures.push(`missing: ${wanted}`);
}
for (const unwanted of ['PUBLICIDAD', 'ANUNCIO OCULTO', 'Suscríbete', 'patrocinadores', 'derechos reservados']) {
  if (text.includes(unwanted)) failures.push(`kept: ${unwanted}`);
}
if (!result.blocks.some((b) => b.t === 'h' && b.x === 'Un trabajo de vecinos')) failures.push('heading lost');
if (!result.blocks.some((b) => b.t === 'q')) failures.push('quote lost');
if (before !== after) failures.push('the script changed the page');

if (failures.length) { console.error('RF-NAV-07 reader: FAIL\n' + failures.join('\n')); process.exit(1); }
console.log(`RF-NAV-07 reader: OK (${result.blocks.length} blocks)`);

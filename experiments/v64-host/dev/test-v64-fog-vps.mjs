// Milestone 1: boot the GEFS desktop image on Fog over the 9ring.
//
// The page is the full basic-vm-harvey-vps equivalent, but libv86 uses its own
// screen adapter and FogNinePDispatcher serves #~/host. The test requires a
// non-blank VGA canvas and a guest read of a Fog-authored file.
import { chromium } from 'playwright';
import { existsSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';
import { startServer } from './serve.mjs';

const root = fileURLToPath(new URL('..', import.meta.url));
const project = join(root, 'FogV64Host', 'FogV64Host.csproj');
const out = join(root, 'out');
const site = join(out, 'wwwroot');
const stage = join(root, 'dev', 'stage-assets.sh');

function run(command, args) {
  const result = spawnSync(command, args, { stdio: 'inherit' });
  if (result.error) throw result.error;
  if (result.status !== 0) throw new Error(`${command} ${args.join(' ')} failed with ${result.status}`);
}

function fail(message) {
  throw new Error(message);
}

if (!existsSync(project)) fail(`FogV64Host project missing: ${project}`);
if (!existsSync(join(root, 'FogV64Host', 'wwwroot', 'assets', 'aspera-vps.gefs'))) {
  run('bash', [stage]);
}

run('dotnet', ['publish', project, '-c', 'Release', '-o', out, '--nologo']);
if (!existsSync(join(site, 'vps.html'))) fail(`published site has no vps.html: ${site}`);

const server = await startServer(site);
const browser = await chromium.launch({ args: ['--no-sandbox'] });
const page = await browser.newPage({ viewport: { width: 1100, height: 900 } });
const errors = [];
page.on('pageerror', (error) => errors.push(`pageerror: ${error.message}`));
page.on('console', (message) => {
  if (message.type() === 'error') errors.push(`console: ${message.text()}`);
});

try {
  const started = Date.now();
  await page.goto(`${server.url}vps.html`, { waitUntil: 'domcontentloaded', timeout: 60000 });
  await page.waitForFunction(() => window.fogVps?.ready === true, null, { timeout: 120000 });

  await page.waitForFunction(
    () => /vps: browser services at \/n\/host|vps: \/n\/host present|aspera: mounted 9ring host at \/n\/host/
      .test(document.querySelector('#serial')?.textContent ?? ''),
    null,
    { timeout: 300000 },
  );

  let canvas = { nonblack: 0, width: 0, height: 0, error: 'not sampled' };
  const canvasStart = Date.now();
  while (Date.now() - canvasStart < 240000) {
    canvas = await page.evaluate(() => window.fogVps.canvasStats());
    if (canvas.nonblack > 10000) break;
    await page.waitForTimeout(3000);
  }
  if (canvas.nonblack <= 10000) fail(`VGA canvas stayed blank: ${JSON.stringify(canvas)}`);
  const desktopMs = Date.now() - started;

  let opened = [];
  const readStart = Date.now();
  while (Date.now() - readStart < 60000) {
    const stats = await page.evaluate(() => window.fogHost.stats());
    opened = stats.opened ?? [];
    if (opened.some((path) => path === 'host/notice' || path.endsWith('/notice'))) break;
    await page.waitForTimeout(250);
  }
  if (!opened.some((path) => path === 'host/notice' || path.endsWith('/notice'))) {
    const serial = await page.evaluate(() => document.querySelector('#serial')?.textContent ?? '');
    fail(`guest did not read the Fog notice file; opened=${JSON.stringify(opened)}\n${serial.slice(-2000)}`);
  }

  const stats = await page.evaluate(async () => {
    for (let i = 0; i < 40; i++) {
      const value = await window.fogHost.stats();
      if (value.pending === 0) return value;
      await new Promise((resolve) => setTimeout(resolve, 50));
    }
    return window.fogHost.stats();
  });
  const serial = await page.evaluate(() => document.querySelector('#serial')?.textContent ?? '');
  if (/read fault|panic:|suicide/.test(serial)) fail(`guest fault:\n${serial.slice(-3000)}`);
  if (!(stats.requests > 0)) fail(`no 9P requests: ${JSON.stringify(stats)}`);
  if (!(stats.reads > 0)) fail(`no guest reads: ${JSON.stringify(stats)}`);
  if (stats.pending !== 0) fail(`requests left pending: ${JSON.stringify(stats)}`);
  if (errors.length) fail(errors.join('\n'));

  const bootMs = await page.evaluate(() => window.fogVps.bootMs);
  console.log(`VPS PHASE PASS requests=${stats.requests} reads=${stats.reads} bootMs=${bootMs} ` +
    `desktopMs=${desktopMs} maxPendingAgeMs=${stats.maxPendingAgeMs.toFixed(1)} ` +
    `canvas=${canvas.width}x${canvas.height} nonblack=${canvas.nonblack} ` +
    `opened=${JSON.stringify(opened)}`);
  console.log('V64-FOG-VPS PASS');
} catch (error) {
  const serial = await page.evaluate(() => document.querySelector('#serial')?.textContent ?? '').catch(() => '');
  const stats = await page.evaluate(() => window.fogHost?.stats?.() ?? null).catch(() => null);
  console.error(`VPS FAIL: ${error.message}`);
  console.error('serial tail:\n' + serial.split('\n').slice(-80).join('\n'));
  console.error('stats: ' + JSON.stringify(stats));
  if (errors.length) console.error(errors.join('\n'));
  throw error;
} finally {
  await page.close();
  await browser.close();
  await server.close();
}

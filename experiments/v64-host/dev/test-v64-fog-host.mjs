// Boot the Halatha Harvey v64 image on Fog's 9P server.
//
// The test is deliberately end-to-end: a real Chromium page, the unchanged
// libv86.mjs, and FogNinePDispatcher inside Blazor WebAssembly. It must fail
// before FogV64Host exists, then pass over virtio-9P and the 9ring.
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

function run(command, args, options = {}) {
  const result = spawnSync(command, args, { stdio: 'inherit', ...options });
  if (result.error) throw result.error;
  if (result.status !== 0) throw new Error(`${command} ${args.join(' ')} failed with ${result.status}`);
}

function fail(message) {
  throw new Error(message);
}

if (!existsSync(project)) {
  fail(`FogV64Host project missing: ${project}`);
}

if (!existsSync(join(root, 'FogV64Host', 'wwwroot', 'assets', 'harvey.32bit'))) {
  run('bash', [stage]);
}

run('dotnet', ['publish', project, '-c', 'Release', '-o', out, '--nologo']);

if (!existsSync(join(site, 'index.html'))) {
  fail(`published site has no index.html: ${site}`);
}

const server = await startServer(site);
const browser = await chromium.launch({ args: ['--no-sandbox'] });

async function phase(transport) {
  const page = await browser.newPage({ viewport: { width: 1100, height: 900 } });
  const errors = [];
  page.on('pageerror', (error) => errors.push(`pageerror: ${error.message}`));
  page.on('console', (message) => {
    if (message.type() === 'error') errors.push(`console: ${message.text()}`);
  });

  const started = Date.now();
  try {
    await page.goto(`${server.url}index.html?transport=${transport}`, { waitUntil: 'domcontentloaded' });
    await page.waitForFunction(() => window.fogHost?.ready === true, null, { timeout: 120000 });
    await page.waitForFunction(
      () => document.querySelector('#serial')?.textContent.includes('Halatha / Harvey on v64') &&
        document.querySelector('#serial')?.textContent.includes('% '),
      null,
      { timeout: 180000 },
    );

    const bootMs = await page.evaluate(() => window.fogHost.bootMs ?? null);
    const elapsed = Date.now() - started;
    let serial = await page.evaluate(() => document.querySelector('#serial')?.textContent ?? '');
    if (transport === 'virtio') {
      if (!serial.includes('#9/0')) fail(`virtio phase did not mount #9/0:\n${serial}`);
    } else if (!serial.includes('#~/host')) {
      fail(`ring phase did not mount #~/host:\n${serial}`);
    }

    await page.fill('#cmd', 'cat /n/host/proof');
    await page.press('#cmd', 'Enter');
    await page.waitForFunction(
      () => document.querySelector('#serial')?.textContent.includes('fog-9p-ok'),
      null,
      { timeout: 30000 },
    );
    await page.waitForFunction(
      () => /fog-9p-ok\s*% /.test(document.querySelector('#serial')?.textContent ?? ''),
      null,
      { timeout: 30000 },
    );
    serial = await page.evaluate(() => document.querySelector('#serial')?.textContent ?? '');
    if (/read fault|panic:|suicide/.test(serial)) fail(`guest fault:\n${serial}`);

    await page.fill('#cmd', 'echo guest-wrote-this > /n/host/fromguest');
    await page.press('#cmd', 'Enter');
    let written = '';
    for (let attempt = 0; attempt < 30; attempt++) {
      written = await page.evaluate(() => window.fogHost.read('/n/host/fromguest'));
      if (written.includes('guest-wrote-this')) break;
      await page.waitForTimeout(100);
    }
    if (!written.includes('guest-wrote-this')) {
      fail(`guest write did not reach Fog: ${JSON.stringify(written)}`);
    }

    let stats;
    for (let attempt = 0; attempt < 40; attempt++) {
      stats = await page.evaluate(() => window.fogHost.stats());
      if (stats.pending === 0) break;
      await page.waitForTimeout(50);
    }
    if (!String(stats.implementation).includes('FogKernelDispatcher')) {
      fail(`unexpected implementation: ${JSON.stringify(stats)}`);
    }
    if (!(stats.requests > 0)) fail(`no 9P requests: ${JSON.stringify(stats)}`);
    if (stats.pending !== 0) fail(`requests left pending: ${JSON.stringify(stats)}`);
    if (stats.maxPendingAgeMs < 0) fail(`invalid maxPendingAgeMs: ${JSON.stringify(stats)}`);

    const js9p = await page.evaluate(() =>
      performance.getEntriesByType('resource').some((entry) => entry.name.includes('js9p2000')));
    if (js9p) fail('page loaded the JavaScript 9P fallback');

    if (errors.length) fail(errors.join('\n'));
    const mount = serial.split('\n').find((line) =>
      line.includes('init: mounting') &&
      (transport === 'virtio' ? line.includes('#9/0') : line.includes('#~')))?.trim();
    console.log(`PHASE ${transport} PASS requests=${stats.requests} bootMs=${bootMs ?? elapsed} ` +
      `maxPendingAgeMs=${stats.maxPendingAgeMs.toFixed(1)} maxRequestMs=${stats.maxRequestMs.toFixed(1)} ` +
      `pending=${stats.pending} mount=${JSON.stringify(mount)} ` +
      `write=${JSON.stringify(written.trim())}`);
  } catch (error) {
    const serial = await page.evaluate(() => document.querySelector('#serial')?.textContent ?? '').catch(() => '');
    const stats = await page.evaluate(() => window.fogHost?.stats?.() ?? null).catch(() => null);
    console.error(`PHASE ${transport} FAIL: ${error.message}`);
    console.error('serial tail:\n' + serial.split('\n').slice(-60).join('\n'));
    console.error('stats: ' + JSON.stringify(stats));
    if (errors.length) console.error(errors.join('\n'));
    throw error;
  } finally {
    await page.close();
  }
}

try {
  await phase('virtio');
  await phase('ring');
  console.log('V64-FOG-HOST PASS');
} finally {
  await browser.close();
  await server.close();
}

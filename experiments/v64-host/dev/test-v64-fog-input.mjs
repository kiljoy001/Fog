// Milestone 3: libv86 injects a mouse click and a keyboard key; the guest reacts.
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

if (!existsSync(join(root, 'FogV64Host', 'wwwroot', 'assets', 'aspera-vps.gefs'))) {
  run('bash', [stage]);
}

run('dotnet', ['publish', project, '-c', 'Release', '-o', out, '--nologo']);
const server = await startServer(site);
const browser = await chromium.launch({ args: ['--no-sandbox'] });
const page = await browser.newPage({ viewport: { width: 1100, height: 900 } });
const errors = [];
page.on('pageerror', (error) => errors.push(`pageerror: ${error.message}`));

try {
  await page.goto(`${server.url}vps.html`, { waitUntil: 'domcontentloaded', timeout: 60000 });
  await page.waitForFunction(() => window.fogVps?.ready === true, null, { timeout: 120000 });
  await page.waitForFunction(
    () => (document.querySelector('#serial')?.textContent ?? '').includes('vps: starting Rio'),
    null,
    { timeout: 300000 },
  );
  let canvas = { nonblack: 0 };
  for (let attempt = 0; attempt < 80; attempt++) {
    canvas = await page.evaluate(() => window.fogVps.canvasStats());
    if (canvas.nonblack > 10000) break;
    await page.waitForTimeout(3000);
  }
  if (canvas.nonblack <= 10000) fail(`desktop did not appear: ${JSON.stringify(canvas)}`);

  const before = await page.evaluate(() => window.fogVps.canvasHash());
  await page.mouse.click(500, 25);
  await page.waitForTimeout(1200);
  const afterBar = await page.evaluate(() => window.fogVps.canvasHash());
  await page.mouse.click(500, 300);
  await page.waitForTimeout(2000);
  const afterShell = await page.evaluate(() => window.fogVps.canvasHash());
  if (before === afterBar && afterBar === afterShell) {
    fail(`mouse clicks did not change the guest display: ${before}/${afterBar}/${afterShell}`);
  }

  await page.evaluate(() => window.fogVps.key(' '.repeat(16)));
  await page.waitForTimeout(800);
  await page.evaluate(() => window.fogVps.key('\n'));
  await page.waitForTimeout(1000);
  await page.evaluate(() => window.fogVps.key(' touch /n/host/input\n'));
  let stat = { missing: true };
  const start = Date.now();
  while (Date.now() - start < 30000) {
    stat = await page.evaluate(() => window.fogHost.stat('host/input'));
    if (!stat.missing) break;
    await page.waitForTimeout(250);
  }
  if (stat.missing) {
    const serial = await page.evaluate(() => document.querySelector('#serial')?.textContent ?? '');
    fail(`key injection did not create host/input: ${JSON.stringify(stat)}\n${serial.slice(-2000)}`);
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
  if (stats.pending !== 0) fail(`requests left pending: ${JSON.stringify(stats)}`);
  if (errors.length) fail(errors.join('\n'));

  console.log(`INPUT PHASE PASS mouseHashes=${before}/${afterBar}/${afterShell} ` +
    `requests=${stats.requests} pending=${stats.pending} file=${JSON.stringify(stat)}`);
  console.log('V64-FOG-INPUT PASS');
} catch (error) {
  const serial = await page.evaluate(() => document.querySelector('#serial')?.textContent ?? '').catch(() => '');
  console.error(`INPUT FAIL: ${error.message}`);
  console.error('serial tail:\n' + serial.split('\n').slice(-60).join('\n'));
  await page.screenshot({ path: '/tmp/opencode/v64-fog-input-fail.png' }).catch(() => {});
  throw error;
} finally {
  await page.close();
  await browser.close();
  await server.close();
}

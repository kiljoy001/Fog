// Milestone 2: the guest creates, writes, wstats, removes and mkdirs in its host tree.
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

if (!existsSync(join(root, 'FogV64Host', 'wwwroot', 'assets', 'aspera-vps.gefs'))) run('bash', [stage]);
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

  const boot = await page.evaluate(() => document.querySelector('#serial')?.textContent ?? '');
  const bootErrors = [
    /vp98: cannot create \/tmp\/vp98/,
    /\/tmp\/usbd\.log: rc: can't open: denied/,
    /\/tmp\/ygg-start\.log: rc: can't open: denied/,
    /mkdir: can't create \/n\/usb: denied/,
  ].filter((pattern) => pattern.test(boot));
  if (bootErrors.length) fail(`ram boot errors remain: ${bootErrors.map(String).join(', ')}\n${boot.slice(-2500)}`);

  const box = await page.locator('#stage canvas').boundingBox();
  await page.mouse.click(box.x + box.width * 0.5, box.y + box.height * 0.03);
  await page.waitForTimeout(1000);
  await page.mouse.click(box.x + box.width * 0.5, box.y + box.height * 0.35);
  await page.waitForTimeout(2000);
  await page.evaluate(() => window.fogVps.key(' '.repeat(16)));
  await page.waitForTimeout(800);
  await page.evaluate(() => window.fogVps.key('\n'));
  await page.waitForTimeout(1000);

  const type = async (command) => {
    await page.evaluate((value) => window.fogVps.key(` ${value} `), command);
    await page.waitForTimeout(500);
    await page.evaluate(() => window.fogVps.key('\n'));
    await page.waitForTimeout(3000);
  };
  const stat = async (path) => page.evaluate((value) => window.fogHost.stat(value), path);
  const waitFor = async (predicate, label) => {
    const start = Date.now();
    while (Date.now() - start < 30000) {
      const value = await stat('host/m2');
      if (predicate(value)) return value;
      await page.waitForTimeout(500);
    }
    const serial = await page.evaluate(() => document.querySelector('#serial')?.textContent ?? '');
    fail(`${label}: ${JSON.stringify(await stat('host/m2'))}\n${serial.slice(-2500)}`);
  };

  await type('mkdir /n/host/m2');
  await waitFor((value) => value.dir === true, 'mkdir did not create host/m2');

  await type('cp /n/host/proof /n/host/m2/file');
  const file = await waitFor((value) => value.missing !== true, 'cp did not create host/m2/file');
  const contents = await page.evaluate(() => window.fogHost.read('host/m2/file'));
  if (!contents.includes('fog-vps-ok')) fail(`cp contents wrong: ${JSON.stringify(contents)}`);

  await type('chmod 600 /n/host/m2/file');
  await page.waitForTimeout(1000);
  const chmod = await stat('host/m2/file');
  if ((chmod.mode & 0o777) !== 0o600) fail(`chmod did not wstat mode: ${JSON.stringify(chmod)}`);

  await type('rm /n/host/m2/file');
  const removed = await stat('host/m2/file');
  if (removed.missing !== true) fail(`rm did not remove file: ${JSON.stringify(removed)}`);

  await type('rm /n/host/m2');
  const removedDir = await stat('host/m2');
  if (removedDir.missing !== true) fail(`rm did not remove directory: ${JSON.stringify(removedDir)}`);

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

  console.log(`WRITE PHASE PASS requests=${stats.requests} pending=${stats.pending} ` +
    `mkdir=dir write=${JSON.stringify(contents.trim())} chmod=${chmod.mode.toString(8)} ` +
    `removeFile=${removed.missing} removeDir=${removedDir.missing}`);
  console.log('V64-FOG-WRITE PASS');
} catch (error) {
  const serial = await page.evaluate(() => document.querySelector('#serial')?.textContent ?? '').catch(() => '');
  console.error(`WRITE FAIL: ${error.message}`);
  console.error('serial tail:\n' + serial.split('\n').slice(-80).join('\n'));
  await page.screenshot({ path: '/tmp/opencode/v64-fog-write-fail.png' }).catch(() => {});
  throw error;
} finally {
  await page.close();
  await browser.close();
  await server.close();
}

// M1 guest exit test: the guest creates, writes, appends, reads and removes
// a file in /home, /tmp, /var and /n, and /n/host is still Fog's host tree.
import { chromium } from 'playwright';
import { existsSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';
import { startServer } from './serve.mjs';

const root = fileURLToPath(new URL('..', import.meta.url));
const project = join(root, 'FogV64Host', 'FogV64Host.csproj');
const out = join(root, 'out');
const site = process.env.VPS_SITE ?? join(out, 'wwwroot');
const stage = join(root, 'dev', 'stage-assets.sh');

function run(command, args) {
  const result = spawnSync(command, args, { stdio: 'inherit' });
  if (result.error) throw result.error;
  if (result.status !== 0) throw new Error(`${command} ${args.join(' ')} failed with ${result.status}`);
}

if (!process.env.VPS_SITE) {
  if (!existsSync(join(root, 'FogV64Host', 'wwwroot', 'assets', 'aspera-vps.gefs'))) run('bash', [stage]);
  run('dotnet', ['publish', project, '-c', 'Release', '-o', out, '--nologo']);
}
if (!existsSync(join(site, 'vps.html'))) throw new Error(`no vps.html in ${site}`);

const trees = [
  ['home', 'ram/home'],
  ['tmp', 'ram/tmp'],
  ['var', 'ram/var'],
  ['n', 'ram/n'],
];

const server = await startServer(site);
const browser = await chromium.launch({ args: ['--no-sandbox'] });
const page = await browser.newPage({ viewport: { width: 1100, height: 900 } });
const errors = [];
page.on('pageerror', (error) => errors.push(`pageerror: ${error.message}`));

try {
  await page.goto(`${server.url}vps.html`, { waitUntil: 'domcontentloaded', timeout: 60000 });
  await page.waitForFunction(() => window.fogVps?.ready === true, null, { timeout: 120000 });
  await page.waitForFunction(
    () => (document.querySelector('#serialtext')?.textContent ?? '').includes('vps: starting Rio'),
    null, { timeout: 300000 },
  );

  let canvas = { nonblack: 0 };
  for (let attempt = 0; attempt < 120; attempt++) {
    canvas = await page.evaluate(() => window.fogVps.canvasStats());
    if (canvas.nonblack > 10000) break;
    await page.waitForTimeout(2000);
  }
  if (canvas.nonblack <= 10000) throw new Error(`desktop did not appear: ${JSON.stringify(canvas)}`);

  // The same focus sequence as the input test.
  await page.waitForTimeout(3000);
  const box = await page.locator('#stage canvas').boundingBox();
  await page.mouse.click(box.x + box.width * 0.5, box.y + box.height * 0.03);
  await page.waitForTimeout(1000);
  await page.mouse.click(box.x + box.width * 0.5, box.y + box.height * 0.35);
  await page.waitForTimeout(2000);
  await page.evaluate(() => window.fogVps.key(' '.repeat(16)));
  await page.waitForTimeout(800);
  await page.evaluate(() => window.fogVps.key('\n'));
  await page.waitForTimeout(1500);

  const stat = (path) => page.evaluate((value) => window.fogHost.stat(value), path);
  const read = (path) => page.evaluate((value) => window.fogHost.read(value), path);
  const serialTail = async () => (await page.evaluate(() =>
    document.querySelector('#serialtext')?.textContent ?? '')).split('\n').slice(-40).join('\n');

  // The guest test script is a read-only fixture in the Fog tree.
  const fixture = await read('n/host/ram-tree-test.rc');
  if (!fixture.includes('echo first > /home/m1')) {
    throw new Error('ram-tree test fixture is missing from /n/host');
  }

  let started = false;
  for (let attempt = 0; attempt < 8 && !started; attempt++) {
    await page.evaluate(() => window.emulator.keyboard_send_scancodes([0x01, 0x81]));
    await page.waitForTimeout(300);
    await page.evaluate(() => window.fogVps.key(' rc /n/host/ram-tree-test.rc\n'));
    for (let poll = 0; poll < 40; poll++) {
      if ((await stat('ram/home/m1.done')).missing !== true) {
        started = true;
        break;
      }

      await page.waitForTimeout(250);
    }

    if (!started) {
      await page.evaluate(() => window.fogVps.key('\n'));
      await page.waitForTimeout(500);
    }
  }

  if (!started) throw new Error(`guest did not run /n/host/ram-tree-test.rc\n${await serialTail()}`);

  const waitText = async (path, expected, label) => {
    for (let attempt = 0; attempt < 40; attempt++) {
      if ((await stat(path)).missing !== true && await read(path) === expected) return;
      await page.waitForTimeout(250);
    }

    throw new Error(`${label}: ${path} did not become ${JSON.stringify(expected)}\n${await serialTail()}`);
  };

  const waitMissing = async (path, label) => {
    for (let attempt = 0; attempt < 40; attempt++) {
      if ((await stat(path)).missing === true) return;
      await page.waitForTimeout(250);
    }

    throw new Error(`${label}: ${path} still exists\n${await serialTail()}`);
  };

  for (const [tree, host] of trees) {
    await waitText(`${host}/m1.evidence`, 'first\nsecond\n', `${tree} create/write/append/read`);
    await waitMissing(`${host}/m1`, `${tree} remove`);
    console.log(`RAM TREE ${tree} PASS`);
  }

  await waitText('ram/home/nhost.evidence', 'fog-vps-ok\n', '/n/host proof');
  await waitText('ram/home/m1.done', 'done\n', 'script completion');
  if (!(await read('n/host/proof')).includes('fog-vps-ok')) {
    throw new Error('/n/host is not Fog\'s host tree');
  }

  const stats = await page.evaluate(() => window.fogHost.stats());
  if (stats.pending !== 0) throw new Error(`pending requests: ${JSON.stringify(stats)}`);
  const serial = await page.evaluate(() => document.querySelector('#serialtext')?.textContent ?? '');
  if (/read fault|panic:|suicide/.test(serial)) throw new Error(`guest fault:\n${serial.slice(-3000)}`);
  if (errors.length) throw new Error(errors.join('\n'));
  console.log(`RAM TREES PASS requests=${stats.requests} pending=${stats.pending} ` +
    `/n/host=${JSON.stringify((await read('n/host/proof')).trim())}`);
  console.log('V64-FOG-RAM-TREES PASS');
} catch (error) {
  const serial = await page.evaluate(() => document.querySelector('#serialtext')?.textContent ?? '').catch(() => '');
  console.error(`RAM TREES FAIL: ${error.message}`);
  console.error('serial tail:\n' + serial.split('\n').slice(-80).join('\n'));
  await page.screenshot({ path: '/tmp/opencode/v64-fog-ram-trees-fail.png' }).catch(() => {});
  throw error;
} finally {
  await page.close();
  await browser.close();
  await server.close();
}

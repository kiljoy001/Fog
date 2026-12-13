// M2 R3 guest exit test: /n/local is the page drive, with create/write,
// append, range read, offset write that does not truncate, remove, and
// persistence across a page reload.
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

const server = await startServer(site);
const browser = await chromium.launch({ args: ['--no-sandbox'] });
const page = await browser.newPage({ viewport: { width: 1100, height: 900 } });
const errors = [];
page.on('pageerror', (error) => errors.push(`pageerror: ${error.message}`));

async function boot() {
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
}

async function focusShell() {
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
}

const stat = (path) => page.evaluate((value) => window.fogHost.stat(value), path);
const read = (path) => page.evaluate((value) => window.fogHost.read(value), path);
const serialTail = async () => (await page.evaluate(() =>
  document.querySelector('#serialtext')?.textContent ?? '')).split('\n').slice(-40).join('\n');

async function waitText(path, expected, label) {
  for (let attempt = 0; attempt < 40; attempt++) {
    if ((await stat(path)).missing !== true && await read(path) === expected) return;
    await page.waitForTimeout(250);
  }

  const actual = await read(path).catch(() => null);
  throw new Error(`${label}: ${path} did not become ${JSON.stringify(expected)} (got ${JSON.stringify(actual)})\n${await serialTail()}`);
}

async function waitMissing(path, label) {
  for (let attempt = 0; attempt < 40; attempt++) {
    if ((await stat(path)).missing === true) return;
    await page.waitForTimeout(250);
  }

  throw new Error(`${label}: ${path} still exists\n${await serialTail()}`);
}

try {
  await page.goto(`${server.url}vps.html`, { waitUntil: 'domcontentloaded', timeout: 60000 });
  await boot();
  await focusShell();

  const fixture = await read('n/host/drive');
  if (!fixture.includes('echo first > /n/local/m1')) {
    throw new Error('drive test fixture is missing from /n/host');
  }

  let started = false;
  for (let attempt = 0; attempt < 8 && !started; attempt++) {
    await page.evaluate(() => window.emulator.keyboard_send_scancodes([0x01, 0x81]));
    await page.waitForTimeout(800);
    await page.evaluate(() => window.fogVps.key(' '.repeat(20) + 'rc /n/host/drive\n'));
    for (let poll = 0; poll < 40; poll++) {
      if ((await stat('ram/n/local/drive.done')).missing !== true) {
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

  if (!started) throw new Error(`guest did not run /n/host/drive\n${await serialTail()}`);

  await waitText('ram/n/local/m1.evidence', 'first\nsecond\n', 'append/read');
  await waitText('ram/n/local/range', 'second', 'range read');
  await waitText('ram/n/local/m1.offset', 'XXrst\nsecond\n', 'offset write');
  await waitMissing('ram/n/local/m1', 'remove');
  console.log('DRIVE GUEST PASS');

  await page.reload({ waitUntil: 'domcontentloaded', timeout: 60000 });
  await page.waitForFunction(() => window.fogVps?.ready === true, null, { timeout: 120000 });
  for (let attempt = 0; attempt < 80; attempt++) {
    if ((await stat('ram/n/local/m1.evidence')).missing !== true) break;
    await page.waitForTimeout(500);
  }

  await waitText('ram/n/local/m1.evidence', 'first\nsecond\n', 'reload persistence');

  const archive = await page.evaluate(() => window.halathaDrive.export());
  await page.evaluate(() => window.halathaDrive.clear());
  await page.reload({ waitUntil: 'domcontentloaded', timeout: 60000 });
  await page.waitForFunction(() => window.fogVps?.ready === true, null, { timeout: 120000 });
  await waitMissing('ram/n/local/m1.evidence', 'clear drive');

  await page.evaluate((json) => window.halathaDrive.import(json), archive);
  await page.reload({ waitUntil: 'domcontentloaded', timeout: 60000 });
  await page.waitForFunction(() => window.fogVps?.ready === true, null, { timeout: 120000 });
  await waitText('ram/n/local/m1.evidence', 'first\nsecond\n', 'import drive');
  console.log('DRIVE EXPORT/IMPORT PASS');

  const fresh = await browser.newContext();
  const freshPage = await fresh.newPage({ viewport: { width: 1100, height: 900 } });
  try {
    await freshPage.goto(`${server.url}vps.html`, { waitUntil: 'domcontentloaded', timeout: 60000 });
    await freshPage.waitForFunction(() => window.fogVps?.ready === true, null, { timeout: 120000 });
    await freshPage.evaluate((json) => window.halathaDrive.import(json), archive);
    await freshPage.reload({ waitUntil: 'domcontentloaded', timeout: 60000 });
    await freshPage.waitForFunction(() => window.fogVps?.ready === true, null, { timeout: 120000 });
    let evidence = null;
    for (let attempt = 0; attempt < 80; attempt++) {
      const value = await freshPage.evaluate((path) => window.fogHost.stat(path), 'ram/n/local/m1.evidence');
      if (value.missing !== true) {
        evidence = await freshPage.evaluate((path) => window.fogHost.read(path), 'ram/n/local/m1.evidence');
        break;
      }

      await freshPage.waitForTimeout(500);
    }

    if (evidence !== 'first\nsecond\n') {
      throw new Error(`fresh profile import did not restore the drive: ${JSON.stringify(evidence)}`);
    }

    console.log('DRIVE FRESH PROFILE PASS');
  } finally {
    await fresh.close();
  }

  const stats = await page.evaluate(() => window.fogHost.stats());
  if (stats.pending !== 0) throw new Error(`pending requests: ${JSON.stringify(stats)}`);
  if (errors.length) throw new Error(errors.join('\n'));
  console.log(`DRIVE RELOAD PASS requests=${stats.requests} pending=${stats.pending}`);
  console.log('V64-FOG-DRIVE PASS');
} catch (error) {
  const serial = await page.evaluate(() => document.querySelector('#serialtext')?.textContent ?? '').catch(() => '');
  console.error(`DRIVE FAIL: ${error.message}`);
  console.error('serial tail:\n' + serial.split('\n').slice(-80).join('\n'));
  await page.screenshot({ path: '/tmp/opencode/v64-fog-drive-fail.png' }).catch(() => {});
  throw error;
} finally {
  await page.close();
  await browser.close();
  await server.close();
}

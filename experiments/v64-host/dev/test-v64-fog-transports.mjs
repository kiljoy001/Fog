// M0: the Fog host serves the same tree over virtio-9P and the 9ring.
// The gate is a regression: it must pass against the current host.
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

if (!existsSync(project)) throw new Error(`missing project: ${project}`);
if (!existsSync(join(root, 'FogV64Host', 'wwwroot', 'assets', 'harvey.32bit'))) {
  run('bash', [stage]);
}
run('dotnet', ['publish', project, '-c', 'Release', '-o', out, '--nologo']);
if (!existsSync(join(site, 'index.html'))) throw new Error(`no index.html in ${site}`);

const server = await startServer(site);
const browser = await chromium.launch({ args: ['--no-sandbox'] });

async function phase(transport) {
  const page = await browser.newPage({ viewport: { width: 1100, height: 900 } });
  const errors = [];
  page.on('pageerror', (error) => errors.push(`pageerror: ${error.message}`));
  page.on('console', (message) => {
    if (message.type() === 'error') errors.push(`console: ${message.text()}`);
  });
  try {
    await page.goto(`${server.url}index.html?transport=${transport}`, {
      waitUntil: 'domcontentloaded', timeout: 60000,
    });
    await page.waitForFunction(() => window.fogHost?.ready === true, null, { timeout: 120000 });
    await page.waitForFunction(
      () => (document.querySelector('#serial')?.textContent ?? '').includes('% '),
      null, { timeout: 180000 },
    );
    await page.fill('#cmd', 'cat /n/host/proof');
    await page.press('#cmd', 'Enter');
    await page.waitForFunction(
      () => /fog-9p-ok\s*% /.test(document.querySelector('#serial')?.textContent ?? ''),
      null, { timeout: 30000 },
    );

    const serial = await page.evaluate(() => document.querySelector('#serial')?.textContent ?? '');
    const hostProof = await page.evaluate(() => window.fogHost.read('n/host/proof'));
    const stats = await page.evaluate(() => window.fogHost.stats());
    const wanix = await page.evaluate(() =>
      typeof window.wanix !== 'undefined' ||
      document.querySelector('wanix-namespace, wanix-bind, wanix-vm') !== null);
    const js9p = await page.evaluate(() =>
      performance.getEntriesByType('resource').some((entry) => entry.name.includes('js9p2000')));

    const mount = transport === 'virtio' ? '#9/0' : '#~/host';
    if (!serial.includes(mount)) throw new Error(`${transport} did not mount ${mount}`);
    if (!hostProof.includes('fog-9p-ok')) throw new Error(`host proof missing: ${JSON.stringify(hostProof)}`);
    if (!String(stats.implementation).includes('FogKernelDispatcher')) {
      throw new Error(`unexpected implementation: ${JSON.stringify(stats)}`);
    }
    if (stats.pending !== 0) throw new Error(`pending requests: ${JSON.stringify(stats)}`);
    if (wanix) throw new Error('page loaded wanix');
    if (js9p) throw new Error('page loaded the JavaScript 9P fallback');
    if (errors.length) throw new Error(errors.join('\n'));

    console.log(`TRANSPORT ${transport} PASS mount=${mount} requests=${stats.requests} ` +
      `pending=${stats.pending} proof=${JSON.stringify(hostProof.trim())}`);
    return { transport, mount, requests: stats.requests };
  } finally {
    await page.close();
  }
}

try {
  const seen = [];
  for (const transport of ['virtio', 'ring']) seen.push(await phase(transport));
  const [virtio, ring] = seen;
  console.log(`TRANSPORT MATRIX PASS virtio=${virtio.requests} ring=${ring.requests}`);
} finally {
  await browser.close();
  await server.close();
}

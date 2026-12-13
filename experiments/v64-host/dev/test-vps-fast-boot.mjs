// Fast boot: the display stack must log every readiness line and never
// time out. The last-ready delta and the shell-window delta are
// measurements, not limits: Rio startup through start.rc is the next
// target.
//
// VPS_WWWROOT points at a published site (default ../out/wwwroot).
import { chromium } from 'playwright';
import { existsSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';
import { startServer } from './serve.mjs';

const site = process.env.VPS_WWWROOT ??
  fileURLToPath(new URL('../out/wwwroot', import.meta.url));
if (!existsSync(join(site, 'vps.html'))) {
  console.error(`VPS page missing: ${join(site, 'vps.html')} (set VPS_WWWROOT)`);
  process.exit(2);
}

const server = await startServer(site);
const browser = await chromium.launch({ args: ['--no-sandbox'] });
const page = await browser.newPage({ viewport: { width: 1100, height: 900 } });

await page.addInitScript(() => {
  window.__lines = [];
  window.__buf = '';
  window.__prev = '';
  const install = () => {
    const el = document.querySelector('#serialtext');
    if (!el) { setTimeout(install, 10); return; }
    const take = () => {
      const text = el.textContent;
      if (text === window.__prev) return;
      const add = text.startsWith(window.__prev) ? text.slice(window.__prev.length) : text;
      window.__prev = text;
      window.__buf += add;
      let i;
      while ((i = window.__buf.indexOf('\n')) >= 0) {
        window.__lines.push({ t: performance.now(), line: window.__buf.slice(0, i).replace(/\r$/, '') });
        window.__buf = window.__buf.slice(i + 1);
      }
    };
    take();
    new MutationObserver(take).observe(el, { childList: true, characterData: true, subtree: true });
  };
  install();
});

try {
  await page.goto(`${server.url}vps.html`, { waitUntil: 'domcontentloaded', timeout: 60000 });
  await page.waitForFunction(() => window.fogVps?.ready === true, null, { timeout: 120000 });

  let rio = null;
  const waitRio = Date.now() + 120000;
  while (Date.now() < waitRio) {
    rio = await page.evaluate(() => window.__lines.find((e) => e.line.includes('vps: starting Rio')) ?? null);
    if (rio) break;
    await page.waitForTimeout(25);
  }
  if (!rio) throw new Error('vps: starting Rio never appeared');

  await page.evaluate(() => {
    window.__samples = [];
    const sample = () => {
      const canvas = document.querySelector('#screen canvas') ?? document.querySelector('canvas');
      if (!canvas) return;
      const ctx = canvas.getContext('2d');
      if (!ctx) return;
      const cx = Math.max(0, Math.floor(canvas.width / 2) - 128);
      const cy = Math.max(0, Math.floor(canvas.height / 2) - 128);
      const data = ctx.getImageData(cx, cy, 256, 256).data;
      let nonblack = 0, total = 0;
      const counts = new Map();
      for (let i = 0; i < data.length; i += 16) {
        const r = data[i], g = data[i + 1], b = data[i + 2];
        if (r > 8 || g > 8 || b > 8) nonblack++;
        const key = ((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3);
        counts.set(key, (counts.get(key) || 0) + 1);
        total++;
      }
      let bestKey = 0, best = 0;
      for (const [k, v] of counts) if (v > best) { best = v; bestKey = k; }
      const r = ((bestKey >> 10) & 31) << 3, g = ((bestKey >> 5) & 31) << 3, b = (bestKey & 31) << 3;
      const flat = Math.max(r, g, b) - Math.min(r, g, b) <= 24;
      const coverage = best / total;
      window.__samples.push({
        t: performance.now(), nonblack, flatColor: [r, g, b],
        coverage: +coverage.toFixed(4),
        strict: !!(flat && (r + g + b) / 3 > 20 && coverage > 0.75),
      });
    };
    sample();
    window.__sampler = setInterval(sample, 250);
  });

  let wallpaper = null;
  let shell = null;
  const deadline = Date.now() + 30000;
  while (Date.now() < deadline) {
    const s = await page.evaluate(() => ({
      samples: window.__samples,
      lines: window.__lines,
    }));
    if (!wallpaper) wallpaper = s.samples.find((x) => x.nonblack > 1000) ?? null;
    shell = s.samples.find((x) => x.strict) ?? null;
    if (shell) break;
    await page.waitForTimeout(100);
  }
  await page.evaluate(() => clearInterval(window.__sampler));

  const lines = await page.evaluate(() => window.__lines);
  const endT = shell?.t ?? (await page.evaluate(() => performance.now()));
  console.error('--- timeline from vps: starting Rio');
  for (const entry of lines) {
    if (entry.t >= rio.t - 1 && entry.t <= endT + 1) {
      console.error(`${(entry.t - rio.t).toFixed(1)}\t${entry.line}`);
    }
  }

  const display = lines.filter((entry) => entry.line.startsWith('display:'));
  const ready = display.filter((entry) => /\bready\s*$/.test(entry.line));
  const timeouts = display.filter((entry) => entry.line.includes('timeout'));
  const stages = ['present9', 'draw9d', 'wm9dev', 'truetypefs'];
  const readyByStage = {};
  for (const entry of ready) {
    const match = entry.line.match(/display:\s+(\S+)\s+ready/);
    if (match) readyByStage[match[1]] = +(entry.t - rio.t).toFixed(1);
  }
  const lastReadyDelta = ready.length
    ? +(Math.max(...ready.map((entry) => entry.t)) - rio.t).toFixed(1) : null;

  const out = {
    rio: rio.t,
    wallpaper: wallpaper?.t ?? null,
    wallpaperDelta: wallpaper ? wallpaper.t - rio.t : null,
    shell: shell?.t ?? null,
    shellDelta: shell ? shell.t - rio.t : null,
    shellColor: shell?.flatColor ?? null,
    shellCoverage: shell?.coverage ?? null,
    displayReady: readyByStage,
    displayLastReadyDelta: lastReadyDelta,
    displayTimeouts: timeouts.map((entry) => +(entry.t - rio.t).toFixed(1)),
  };
  console.log(JSON.stringify(out));

  if (!shell) throw new Error('Rio shell window never appeared');
  if (timeouts.length) {
    throw new Error(`display stage timed out at +${out.displayTimeouts.join(', +')} ms`);
  }
  const missing = stages.filter((stage) => !(stage in readyByStage));
  if (missing.length) throw new Error(`missing display ready lines: ${missing.join(', ')}`);
  console.log('VPS-FAST-BOOT PASS');
} finally {
  await page.close();
  await browser.close();
  await server.close();
}

import { V86 } from './assets/v64/libv86.mjs';

const statusEl = document.querySelector('#status');
const serialPanel = document.querySelector('#serial');
const serialEl = document.querySelector('#serialtext');
const form = document.querySelector('#cmdform');
const cmd = document.querySelector('#cmd');
const enc = new TextEncoder();

const setStatus = (text) => { statusEl.textContent = text; };
const log = (text) => {
  serialEl.textContent += text;
  if (window.fogVps && window.fogVps.bootMs === null &&
      serialEl.textContent.includes('vps: browser services at /n/host')) {
    window.fogVps.bootMs = Math.round(performance.now());
  }
};
window.addEventListener('error', (event) => log(`\n[pageerror] ${event.message}\n`));

function toBase64(bytes) {
  let text = '';
  for (let offset = 0; offset < bytes.length; offset += 0x8000) {
    text += String.fromCharCode(...bytes.subarray(offset, offset + 0x8000));
  }
  return btoa(text);
}

function fromBase64(value) {
  const text = atob(value);
  const bytes = new Uint8Array(text.length);
  for (let i = 0; i < text.length; i++) bytes[i] = text.charCodeAt(i);
  return bytes;
}

// The page drive is a private OPFS folder outside the tree served over 9P.
// The guest sees it only at /n/local; the keyfile stays in another folder.
const DRIVE_FOLDER = 'halatha-drive';

async function driveDirectory() {
  if (navigator.storage?.persist) {
    try { await navigator.storage.persist(); } catch (_) { /* best effort */ }
  }
  const root = await navigator.storage.getDirectory();
  return root.getDirectoryHandle(DRIVE_FOLDER, { create: true });
}

async function driveList() {
  const directory = await driveDirectory();
  const files = [];
  const walk = async (handle, prefix) => {
    for await (const [name, child] of handle.entries()) {
      const path = prefix ? `${prefix}/${name}` : name;
      if (child.kind === 'file') {
        const file = await child.getFile();
        files.push({ path, data: toBase64(new Uint8Array(await file.arrayBuffer())) });
      } else {
        await walk(child, path);
      }
    }
  };
  await walk(directory, '');
  return files;
}

async function driveReplace(json) {
  const rows = JSON.parse(json);
  for (const row of rows) {
    if (!row.path || row.path.startsWith('/') ||
        row.path.split('/').some((part) => !part || part === '.' || part === '..')) {
      throw new Error(`invalid drive path: ${row.path}`);
    }
  }

  const root = await navigator.storage.getDirectory();
  await root.removeEntry(DRIVE_FOLDER, { recursive: true }).catch(() => {});
  const directory = await root.getDirectoryHandle(DRIVE_FOLDER, { create: true });
  for (const row of rows) {
    const parts = row.path.split('/');
    let current = directory;
    for (const part of parts.slice(0, -1)) {
      current = await current.getDirectoryHandle(part, { create: true });
    }
    const file = await current.getFileHandle(parts[parts.length - 1], { create: true });
    const writable = await file.createWritable();
    await writable.write(fromBase64(row.data));
    await writable.close();
  }
  return true;
}

window.halathaDrive = {
  async list() { return JSON.stringify(await driveList()); },
  replace: driveReplace,
  async export() { return JSON.stringify(await driveList()); },
  import: driveReplace,
  async clear() {
    const root = await navigator.storage.getDirectory();
    await root.removeEntry(DRIVE_FOLDER, { recursive: true }).catch(() => {});
    return true;
  },
};

const fog = {
  ready: false,
  bootMs: null,
  async handle(bytes) {
    const reply = await DotNet.invokeMethodAsync('FogV64Host', 'Handle', toBase64(bytes));
    return reply ? fromBase64(reply) : null;
  },
  async stats() {
    return JSON.parse(await DotNet.invokeMethodAsync('FogV64Host', 'Stats'));
  },
  async read(path) {
    return await DotNet.invokeMethodAsync('FogV64Host', 'ReadFile', path);
  },
  async stat(path) {
    return JSON.parse(await DotNet.invokeMethodAsync('FogV64Host', 'StatFile', path));
  },
};
window.fogHost = fog;

function canvasStats() {
  const canvas = document.querySelector('#screen canvas') ?? document.querySelector('canvas');
  if (!canvas) return { nonblack: 0, width: 0, height: 0, error: 'no canvas' };
  try {
    const context = canvas.getContext('2d');
    if (!context) return { nonblack: 0, width: canvas.width, height: canvas.height, error: 'no 2d context' };
    const data = context.getImageData(0, 0, canvas.width, canvas.height).data;
    let nonblack = 0;
    for (let i = 0; i < data.length; i += 16) {
      if (data[i] > 8 || data[i + 1] > 8 || data[i + 2] > 8) nonblack++;
    }
    return { nonblack, width: canvas.width, height: canvas.height };
  } catch (error) {
    return { nonblack: 0, width: canvas.width, height: canvas.height, error: String(error) };
  }
}

async function preload(path, label) {
  const response = await fetch(new URL(path, location.href));
  if (!response.ok) throw new Error(`${path}: HTTP ${response.status}`);
  const total = Number(response.headers.get('content-length')) || 0;
  const chunks = [];
  let loaded = 0;
  if (response.body) {
    const reader = response.body.getReader();
    for (;;) {
      const { done, value } = await reader.read();
      if (done) break;
      chunks.push(value);
      loaded += value.byteLength;
      if (total) setStatus(`loading ${label}… ${Math.min(100, Math.round(100 * loaded / total))}%`);
    }
  } else {
    const buffer = await response.arrayBuffer();
    chunks.push(new Uint8Array(buffer));
    loaded = buffer.byteLength;
  }
  setStatus(`loaded ${label} (${loaded} bytes)`);
  return URL.createObjectURL(new Blob(chunks, { type: 'application/octet-stream' }));
}

let vm;
try {
  setStatus('starting Blazor…');
  await Blazor.start();
  for (let i = 0; i < 200 && !document.querySelector('[data-fog-app="ready"]'); i++) {
    await new Promise((resolve) => setTimeout(resolve, 25));
  }
  setStatus('building Fog host tree…');
  await DotNet.invokeMethodAsync('FogV64Host', 'InitVps');

  setStatus('loading Harvey…');
  const [kernel, image, bios, vgabios] = await Promise.all([
    preload('assets/harvey-vps.32bit', 'kernel'),
    preload('assets/aspera-vps.gefs', 'GEFS desktop image'),
    preload('assets/v64/seabios.bin', 'BIOS'),
    preload('assets/v64/vgabios.bin', 'VGA BIOS'),
  ]);

  const filesystem = {
    handle9p(req, reply) {
      fog.handle(req).then((out) => { if (out) reply(out); }, (error) => {
        log(`\n[fog9p] ${error.message || error}\n`);
        console.error('fog9p', error);
      });
    },
    ring: true,
  };

  vm = new V86({
    wasm_path: new URL('assets/v64/v86.wasm', location.href).href,
    graphics_adapter: 'bochs_vga',
    cpu_type: 'x86_64',
    acpi: true,
    memory_size: 1024 * 1024 * 1024,
    bios: { url: bios },
    vga_bios: { url: vgabios },
    multiboot: { url: kernel },
    initrd: { url: image },
    cmdline: 'bootargs=local!#9/0 nobootprompt=local gefsroot=1',
    filesystem,
    net_device: { type: 'virtio' },
    screen_container: document.querySelector('#stage'),
    autostart: true,
    disable_speaker: true,
  });
  window.emulator = vm;

  const fogVps = {
    ready: true,
    bootMs: null,
    canvasStats,
    canvasHash() {
      const canvas = document.querySelector('#screen canvas') ?? document.querySelector('canvas');
      if (!canvas) return 0;
      try {
        const data = canvas.getContext('2d').getImageData(0, 0, canvas.width, canvas.height).data;
        let hash = 2166136261;
        for (let i = 0; i < data.length; i += 16) {
          hash ^= data[i];
          hash = Math.imul(hash, 16777619) >>> 0;
        }
        return hash >>> 0;
      } catch {
        return 0;
      }
    },
    type(text) { vm.serial_send_bytes('0', enc.encode(text)); },
    async text(value) {
      await vm.keyboard_send_text(value, 80);
      await vm.keyboard_send_keys([13], 100);
    },
    async key(text) {
      const keys = {
        ' ': 0x39, '/': 0x35, '.': 0x34, '-': 0x0c, '\n': 0x1c,
        '`': 0x29, "'": 0x28,
        0: 0x0b, 1: 0x02, 2: 0x03, 3: 0x04, 4: 0x05, 5: 0x06,
        6: 0x07, 7: 0x08, 8: 0x09, 9: 0x0a,
        a: 0x1e, b: 0x30, c: 0x2e, d: 0x20, e: 0x12, f: 0x21, g: 0x22,
        h: 0x23, i: 0x17, j: 0x24, k: 0x25, l: 0x26, m: 0x32, n: 0x31,
        o: 0x18, p: 0x19, q: 0x10, r: 0x13, s: 0x1f, t: 0x14, u: 0x16,
        v: 0x2f, w: 0x11, x: 0x2d, y: 0x15, z: 0x2c,
      };
      for (const character of text) {
        const scancode = keys[character];
        if (scancode === undefined) continue;
        vm.keyboard_send_scancodes([scancode]);
        await new Promise((resolve) => setTimeout(resolve, 60));
        vm.keyboard_send_scancodes([scancode | 0x80]);
        await new Promise((resolve) => setTimeout(resolve, 100));
      }
    },
  };
  window.fogVps = fogVps;
  setStatus('Harvey GEFS over Fog');
  statusEl.style.display = 'none';

  const toggleSerial = () => serialPanel.classList.toggle('open');
  document.querySelector('#serialtoggle').addEventListener('click', toggleSerial);
  document.querySelector('#serialclose').addEventListener('click', toggleSerial);
  document.addEventListener('keydown', (event) => {
    if (event.ctrlKey && event.altKey && event.key.toLowerCase() === 'l') {
      event.preventDefault();
      toggleSerial();
    }
  });
  fogVps.toggleSerial = toggleSerial;

  for (const event of ['emulator-ready', 'emulator-loaded', 'emulator-started', 'emulator-stopped', 'emulator-error']) {
    vm.add_listener(event, (payload) => log(`\n[${event}]${payload?.message ? ` ${payload.message}` : ''}\n`));
  }
  vm.add_listener('serial0-output-byte', (byte) => log(String.fromCharCode(byte)));

  form.addEventListener('submit', (event) => {
    event.preventDefault();
    vm.serial_send_bytes('0', enc.encode(cmd.value + '\n'));
    cmd.value = '';
  });
} catch (error) {
  setStatus(`failed: ${error.message || error}`);
  log(`\n[startup] ${error.stack || error}\n`);
  throw error;
}

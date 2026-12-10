import { V86 } from './assets/v64/libv86.mjs';

const statusEl = document.querySelector('#status');
const serialEl = document.querySelector('#serial');
const form = document.querySelector('#cmdform');
const cmd = document.querySelector('#cmd');
const transport = new URLSearchParams(location.search).get('transport') === 'ring' ? 'ring' : 'virtio';
const enc = new TextEncoder();

const setStatus = (text) => { statusEl.textContent = text; };
const log = (text) => {
  serialEl.textContent += text;
  if (window.fogHost && window.fogHost.bootMs === null && serialEl.textContent.includes('% ')) {
    window.fogHost.bootMs = Math.round(performance.now());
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

const fog = {
  ready: false,
  bootMs: null,
  transport,
  assembly: 'NinePSharp.Fog.Server',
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
};
window.fogHost = fog;

async function fetchBlob(path) {
  const response = await fetch(new URL(path, location.href));
  if (!response.ok) throw new Error(`${path}: HTTP ${response.status}`);
  return URL.createObjectURL(await response.blob());
}

try {
  setStatus('starting Blazor…');
  await Blazor.start();
  for (let i = 0; i < 200 && !document.querySelector('[data-fog-app="ready"]'); i++) {
    await new Promise((resolve) => setTimeout(resolve, 25));
  }
  setStatus('building Fog namespace…');
  await DotNet.invokeMethodAsync('FogV64Host', 'Init');

  setStatus('loading Harvey…');
  const [kernel, bios, vgabios] = await Promise.all([
    fetchBlob('assets/harvey.32bit'),
    fetchBlob('assets/v64/seabios.bin'),
    fetchBlob('assets/v64/vgabios.bin'),
  ]);

  const filesystem = {
    handle9p(req, reply) {
      fog.handle(req).then((out) => { if (out) reply(out); }, (error) => {
        log(`\n[fog9p] ${error.message || error}\n`);
        console.error('fog9p', error);
      });
    },
  };
  if (transport === 'ring') filesystem.ring = true;

  const vm = new V86({
    wasm_path: new URL('assets/v64/v86.wasm', location.href).href,
    graphics_adapter: 'bochs_vga',
    cpu_type: 'x86_64',
    acpi: true,
    memory_size: 512 * 1024 * 1024,
    bios: { url: bios },
    vga_bios: { url: vgabios },
    multiboot: { url: kernel },
    cmdline: 'bootargs=local!#9/0 nobootprompt=local',
    filesystem,
    net_device: { type: 'virtio' },
    screen_container: document.querySelector('#screen'),
    autostart: true,
    disable_speaker: true,
  });
  window.emulator = vm;
  fog.ready = true;
  setStatus(`Harvey on ${transport}`);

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

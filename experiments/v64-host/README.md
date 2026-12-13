# v64 on Fog's 9P server

Boot halatha's Harvey v64 image in the browser with `libv86.mjs` unchanged
and a Fog Kernel `Process` namespace served by `FogKernelDispatcher` from
Blazor WebAssembly.

## Run

```sh
cd experiments/v64-host
npm install
bash dev/stage-assets.sh          # reads /home/scott/Repo/halatha; set HALATHA=...
npm test                          # serial Harvey: virtio-9P then 9ring
npm run test:vps                  # GEFS desktop over the 9ring
npm run test:input                # mouse click + keyboard via libv86
npm run test:write                # mkdir/write/wstat/remove through the guest
```

`dev/stage-assets.sh` copies the read-only halatha kernel, rootfs, GEFS
desktop image, v86 and BIOS files into the gitignored
`FogV64Host/wwwroot/assets/` and verifies their SHA-256 values. The GEFS
image is copied with `cp --sparse=always`. `npm test` publishes
`FogV64Host` into the ignored `out/`, serves it on an ephemeral loopback
port, boots both serial transports, asserts the guest reads `fog-9p-ok`
from `/n/host/proof`, and asserts the guest's
`echo guest-wrote-this > /n/host/fromguest` is visible on the Fog side.
`npm run test:vps` boots the GEFS desktop over the 9ring and asserts a
non-blank Rio canvas plus the guest's read of the Fog-authored
`host/notice`. `npm run test:write` drives the guest shell through
mkdir, create/write, chmod/wstat, remove and directory remove, checking
the Fog side after each. `npm run test:input` injects a mouse click and
keyboard text at 1600x1000 and checks the guest creates `host/input`; it
also asserts `image-rendering: auto`, a 4:3 canvas within 1%, a hidden
status/serial panel, the serial toggle, and that a backtick reaches the
guest rather than opening the page's serial panel.

## Files

- `FogV64Host/FogHostService.cs` — `[JSInvokable]` Init/InitVps/Handle/Stats
  over `FogKernelDispatcher` and `FogKernel.BootAsync`.
- `FogV64Host/BrowserHostConsole.cs` and `BrowserHostNetwork.cs` — browser
  replacements for the Kernel's console and socket-backed host defaults.
- `FogV64Host/BrowserFogAttachPolicy.cs` — the page's one local
  certificate-less attach policy.
- `FogV64Host/BrowserFogTree.cs` — the previous in-memory tree, unused.
- `FogV64Host/wwwroot/v64-host.js` — starts Blazor, then `V86` with
  `filesystem.handle9p` wired to Fog.
- `FogV64Host/wwwroot/vps.html` and `vps.js` — the GEFS desktop over
  the 9ring with libv86's page screen adapter.
- `dev/red-first.txt` and `dev/red-first-vps.txt` — the recorded reds.

The design, the allowed policy surface, the assets, the measured
virtio/9ring results and what the experiment does not prove are in
[`docs/v64-host-experiment.md`](../../docs/v64-host-experiment.md).

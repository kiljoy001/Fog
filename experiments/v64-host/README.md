# v64 on Fog's 9P server

Boot halatha's Harvey v64 image in the browser with `libv86.mjs` unchanged
and Fog's `FogNinePDispatcher` / `FogSession` / `FogFileTree` serving the
host namespace from Blazor WebAssembly.

## Run

```sh
cd experiments/v64-host
npm install
bash dev/stage-assets.sh          # reads /home/scott/Repo/halatha; set HALATHA=...
npm test                          # virtio-9P then 9ring
```

`dev/stage-assets.sh` copies the read-only halatha kernel, rootfs, v86 and
BIOS files into the gitignored `FogV64Host/wwwroot/assets/` and verifies
their SHA-256 values. `npm test` publishes `FogV64Host` into the ignored
`out/`, serves it on an ephemeral loopback port, boots both transports, asserts the guest reads `fog-9p-ok` from
`/n/host/proof`, and asserts the guest's
`echo guest-wrote-this > /n/host/fromguest` is visible on the Fog side.

## Files

- `FogV64Host/BrowserFogTree.cs` — `FogFileTree` over the staged rootfs.
- `FogV64Host/BrowserFogAttachPolicy.cs` — the page's one local
  certificate-less attach policy.
- `FogV64Host/FogHostService.cs` — `[JSInvokable]` Init/Handle/Stats on
  `FogNinePDispatcher`.
- `FogV64Host/wwwroot/v64-host.js` — starts Blazor, then `V86` with
  `filesystem.handle9p` wired to Fog.
- `dev/red-first.txt` — the recorded red before the host existed.

The design, the allowed policy surface, the assets, the measured
virtio/9ring results and what the experiment does not prove are in
[`docs/v64-host-experiment.md`](../../docs/v64-host-experiment.md).

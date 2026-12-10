# v64 browser host: can Fog replace wanix's 9P server?

Status: investigation and experiment proposal. No v64-host code has been
written yet. Everything below was read from the read-only checkouts or
measured with throwaway probes under `/tmp/opencode`.

Branch: `v64-host`, from Fog `network`. Worktree:
`/home/scott/Repo/Fog-wt/v64-host`.

## 1. What halatha does today

There are two v64 pages, and they reach the host 9P tree by different
transports but the same JavaScript callback.

### 1.1 `basic-v64-harvey.html` (virtio-9P, serial shell)

`/home/scott/Repo/halatha-public/examples/basic-v64-harvey.html`

- `libv86.mjs` runs on the page thread.
- The page builds a JavaScript `NineP2000` tree
  (`extras/harvey/js9p2000.js`) and fills it from
  `local/harvey/rootfs/{boot/boot,boot/init,bin/rc,...}` (lines 25-39).
- v86 gets `filesystem: { handle9p: (req, reply) => p9.handle(req, reply) }`
  (line 57). There is no wanix runtime on this page.
- The guest mounts that tree through virtio-9P (`#9/0`) at `/` and at
  `/n/host`; `sys/src/9/port/initcode.c:101-138` does both mounts. The
  image's `boot/init` in `local/harvey/rootfs` prints
  `init: mounted #9/0 at /n/host`.

This is the smallest real target: a Harvey kernel, a root tree, and
`/n/host`, with no screen, no relay, and no wanix.

### 1.2 `basic-vm-harvey-vps.html` (9ring, GEFS desktop)

`/home/scott/Repo/halatha-public/examples/basic-vm-harvey-vps.html`

- The page uses the wanix custom elements:
  `<wanix-namespace>`, `<wanix-bind>`, `<wanix-vm>` (lines 154-177).
- `runwanix` is `dist/wanix.js` / `dist/wanix.wasm`, a Go wasm kernel.
- The guest is the GEFS image `local/aspera/aspera-vps.gefs` plus
  `local/aspera/harvey-vps.32bit`, with `gefsroot=1`.
- The GEFS init opens `#~/host` and mounts it at `/n/host`
  (`/home/scott/Repo/harvey/boot/gefs_init.o9:377-382`). `#~` is the
  9ring device; the host side is v86's ring9p device.
- `?host9pTransport=virtio` switches the page back to the `#9/0`
  virtio path for A/B tests (lines 96-102).

### 1.3 The JavaScript/Go boundary

The chain is the same for both transports:

```text
guest kernel
  #9/0 (virtio)  or  #~ (9ring)
        |
        v
libv86.mjs device
  Cj (virtio handle9p)  or  uj (ring9p)
        |
        |  handle9p(req: Uint8Array, reply: (resp: Uint8Array) => void)
        v
wanix v86 worker (v86/main.go)
  p9handler: store reply callback by 9P tag, post req to worker.p9
        |
        v
wanix Go kernel (wasm/wasm.go:175-215)
  _open9P:      P9Channel (message per postMessage) + p9p.Serve(task.NS())
  _open9P2000:  P9PortReadWriter (byte stream) + p9p.Serve(task.NS())
        |
        v
task namespace (host/, ram/, pipe binds, ...)
```

Key files and lines:

- `v86/main.go:51-60` parses `-ring9p`, removes it from the v86 options.
- `v86/main.go:158-196` installs `worker.p9.onmessage`, correlates replies
  by the 9P tag at bytes 5-6, and `p9handler` posts each request to
  `worker.p9`. Unknown tags are dropped (a reply after `Tflush` or a
  duplicate).
- `v86/main.go:198-212` sets `filesystem.handle9p` and
  `filesystem.ring = true` when `-ring9p` is set.
- `web/worker/worker.go:83-143` asks the Go kernel for `_openPort`,
  `_open9P` and `_open9P2000`, then transfers all three MessagePorts to
  the v86 worker.
- `wasm/wasm.go:175-195` `_open9P` is 9P2000 over one MessagePort per
  request/reply. `wasm/wasm.go:197-215` `_open9P2000` is 9P2000 over a
  transparent byte stream (used by the serial relay).
- `fs/p9p/serve.go:26-183` is the actual 9P server. It parses one message
  at a time from an `io.Reader`, dispatches independent fids concurrently,
  keeps same-fid requests ordered, and writes replies. It is 9P2000 (and
  the package also has a client/other dialects, but the page negotiates
  9P2000).

Ring details, from `v64/lib/libv86.mjs` (symbols `uj`, `Cj`):

- `uj` reserves a 2 MiB region at the top of low memory, writes
  `P9_HOST_MAGIC` and version at the base, and publishes the region in the
  Multiboot memory map as type `0x9009` (36873). The guest's `#~` driver
  (`harvey/sys/src/9/port/dev9ring.c`) maps it.
- `uj.poll()` consumes a T slot, calls `handle_fn(request, reply)`, and
  the reply callback writes the R message back into guest RAM and
  publishes a completion. `handle_fn` may call the reply callback
  asynchronously; `poll()` does not wait for it.
- `Cj` (virtio) does the same with a virtqueue and a `tag_bufchain` map.
  It also accepts an asynchronous `handle_fn` reply.
- Therefore the JS boundary is a per-message, tag-correlated,
  asynchronous callback. It does not require the 9P implementation to be
  JavaScript or synchronous.

### 1.4 What the vps page needs from wanix besides 9P

The serial `basic-v64-harvey.html` page needs none of these. The vps page
needs them for the desktop, and a full Fog replacement would need
equivalents, but they are separate from the 9P question:

| wanix service | Where it is used | What a Fog replacement needs |
| --- | --- | --- |
| Task namespace + `p9p.Serve` | the entire host tree at `/vps` and `/n/host` | a 9P2000 server; the experiment uses NinePSharp's server |
| `ramfs/new` bound at `ram/` and `host/` | writable `/home`, `/tmp`, `/var`, `/n` | writable in-memory 9P nodes (`NinePDir`/`NinePFile` can create and write; measured) |
| `#pipe` bound at `host/usbpipe-in/out` | WebUSB bulk streams | a 9P pipe implementation, or omit it for a serial-only experiment |
| `wanix-vm` task/worker | starts `#vm/v86/v86-vm.wasm` as a gojs worker | a normal Web Worker (or the page thread) running `libv86.mjs`; no wanix task model is required |
| screen MessagePort + `OffscreenScreenAdapter` | VGA canvas transfer and rendering | libv86's own screen adapter on the page/worker; no wanix screen |
| `elements/vm.js` input | scancodes/mouse deltas over the screen port | libv86 `keyboard_send_scancodes` and `bus.send` directly |
| WISP relay (`/.well-known/wanix`, `relay=`) | guest TCP over a wisp relay | a static host has no relay; `relay=none` or `wisp://browser`, or omit the NIC for the serial experiment |
| `vps-services.js` | clipboard, uploads, downloads, WebUSB, FIDO, IPFS over the namespace | page-side files in the same Fog 9P tree; not needed for boot |
| diagnostics | `vps-diagnostics.js` | optional; the serial page's `diagnostics.js` is independent |

The important conclusion: the 9P replacement can be proved with the
serial page, and the other services can be added later without changing
the 9P boundary.

## 2. What a Fog-side replacement needs

Fog already depends on `NinePSharp.Server` 0.2.5
(`NinePSharp.Fog.Server/NinePSharp.Fog.Server.csproj`). That package
provides:

- `NinePSharp.Parser.NinePParser.parse(NinePDialect.NineP2000, bytes)`
- `NinePSharp.Server.NinePFSDispatcher`
- `NinePSharp.Server.FileSystem.FileSystemBackend`
- `NinePSharp.Server.FileSystem.NinePDir` / `NinePFile`
- `NinePSharp.Server.NinePConnectionProcessor` for a stream transport

Fog's own `FogNinePDispatcher` is a thin `INinePFSDispatcher` over
`FogSession`/`FogFileTree`/`FogNodePolicy`; the latter requires enrolled
X.509 identities and a TLS transport (`FogNodePolicy.Attach`). That is
more than the browser boot needs. The experiment should use
`NinePFSDispatcher` + `FileSystemBackend` directly (the same library and
wire path Fog builds on), and can later replace `FileSystemBackend` with
a Fog-specific `INinePRequestHandler` if the tree needs Fog semantics.

The per-message bridge is simple:

```csharp
[JSInvokable]
public static async Task<string> Handle(string requestBase64)
{
    var request = Convert.FromBase64String(requestBase64);
    var parsed = NinePParser.parse(NinePDialect.NineP2000, request);
    if (!parsed.IsOk) throw new InvalidOperationException(parsed.ErrorValue.ToString());
    var reply = await dispatcher.DispatchAsync("page", parsed.ResultValue,
                                               NinePDialect.NineP2000, null);
    var serializable = (ISerializable)reply;
    var bytes = new byte[serializable.Size];
    serializable.WriteTo(bytes);
    return Convert.ToBase64String(bytes);
}
```

This is exactly what a `handle9p(req, reply)` implementation can call:

```js
filesystem: {
  handle9p(req, reply) {
    fogHandle(req).then(reply, err => console.error("fog9p", err));
  },
}
```

`reply` may be called later; both v86 paths accept that.

### 2.1 De-risking already done

I built a throwaway Blazor WebAssembly app under `/tmp/opencode` against
`net10.0`, `NinePSharp.Server` 0.2.5 and `NinePSharp.Parser` 0.2.5, with
the exact `Handle` method above, published it, loaded it in headless
Chromium, and exchanged raw 9P2000 frames from Playwright:

```text
version reply 101
attach reply  105
walk reply    111
open reply    113
read reply    117 count 15 body "hello from fog"
```

A second `Tversion`/`Tattach` pair (a second mount of the same tree) also
worked and read a different file. A console test also created a file,
wrote it, clunked it, walked it again, and read the bytes back, so
`NinePDir`/`NinePFile` are writable enough for the guest's `echo >`.

Also measured: the unmodified halatha baseline
`basic-v64-harvey.html` boots in this environment to a `% ` prompt and
`ls /n/host` shows the JavaScript tree's `hb` file. The baseline test is
`node dev/test-harvey-v64-boot.mjs` against a static server on the
halatha checkout.

`dotnet publish` for Blazor warns that the `wasm-tools` workload is not
installed and publishes unoptimized, but the app loads and runs. No
workload install is required for this experiment.

## 3. Assets the boot needs

### 3.1 Minimal serial experiment (`basic-v64-harvey.html`)

Source root: `/home/scott/Repo/halatha` (read-only). Sizes and SHA-256:

| asset | size | SHA-256 |
| --- | ---: | --- |
| `v64/lib/libv86.mjs` | 732205 | `abdc014bcebff0d0c32aa6405e7880b1648b63901164616c299c62a4aee4e463` |
| `v64/lib/v86.wasm` | 2908806 | `1c72aff54b58af4d723fad425f36514d16f234e4c5cfcebfe0caf8053792811f` |
| `v64/lib/v86-bochs-vga.js` | 42206 | `fca10a1e560bc8454b0ae2fedb398975e3f7cb8a10d4215a66eb908ece447064` |
| `v64/bios/seabios.bin` | 131072 | `73e3f359102e3a9982c35fce98eb7cd08f18303ac7f1ba6ebfbe6cdc1c244d98` |
| `v64/bios/vgabios.bin` | 36864 | `a4bc0d80cc3ca028c73dafa8fee396b8d054ce87ebd8abfbd31b06b437607880` |
| `local/harvey/harvey.32bit` | 11768900 | `f60d97be75a816edac06b4cd5c4e2b3f95a141c1f1b02b322244706af21f0f89` |
| `local/harvey/rootfs/boot/boot` | 1506880 | `af698bf81daa0230909b9dc2acf6edc204d1d49e82e74e1a8ef367eef70492c5` |
| `local/harvey/rootfs/boot/init` | 35768 | `f7523ad29a896cd298fe931d3d66e3d43061a15580450c36865f421f20069571` |
| `local/harvey/rootfs/bin/rc` | 266456 | `91029bdb25cc7d8fb32afa1e348a8565f5600244ba4bfe86f116e1dece214281` |
| `local/harvey/rootfs/bin/echo` | 184704 | `68b56f6ea0a8a89bfed1c920963e7efbf4772b791c58ccef97c185970da3b29f` |
| `local/harvey/rootfs/bin/test` | 205776 | `d43acbcb29d295c63c44db419bd479d021528f3af0b8ac084dc4fe7ee86028eb` |
| `local/harvey/rootfs/bin/ls` | 257920 | `5b2c8391d637dbd1e16db484bb82d44d1d238b7098e45b38efbc8c767f3349a9` |
| `local/harvey/rootfs/bin/cat` | 119600 | `7c0004731c354d1c9ccda41f27fb185ba9b8def81a5f93dd1a96713b5c7ec3cc` |
| `local/harvey/rootfs/rc/lib/rcmain` | 632 | `c9f01d2f79ab0f9d8590cc438c32e0ae285c4fc252e1f1cde76956c9f2726854` |

The halatha page's `makeRoot()` also creates the empty directories
`amd64`, `amd64/bin`, `bin`, `boot`, `dev`, `env`, `fd`, `net`, `n`,
`n/host`, `proc`, `srv`, `mnt`. The experiment's Fog tree must contain
those directories and the files above, plus a `n/host/proof` file.

The kernel is 11.7 MiB; the rootfs files above are about 3 MiB together.
They should be copied into a gitignored asset directory by a committed
staging script, not committed.

### 3.2 Full vps page (for reference, not the experiment)

| asset | size | SHA-256 |
| --- | ---: | --- |
| `local/aspera/harvey-vps.32bit` | 8459068 | `f946a0a818157a4c40cd40f97d7b9f81548d8285e8d9c192c3f327b4d90dde81` |
| `local/aspera/aspera-vps.gefs` | 469762048 (sparse; ~170 MiB on disk) | `d918e38359b3951e3240d26714feeb52f666f52f3ad2b3a5bb6a20c6df485f6b` |
| `v86/v86.tgz` (v86-vm.wasm, v86.wasm, BIOS) | 2117703 | `a48ed022c6706cc9b5b2e98c1727996c72411f7041ab8372f94f132aa7274645` |

The vps page also needs the wanix `dist/wanix.js` runtime and
`extras/halatha/vps-services.js`. The experiment does not use them.

## 4. Proposed smallest experiment

### 4.1 Layout

```text
experiments/v64-host/
  README.md
  package.json
  dev/
    stage-assets.sh       copies the read-only halatha assets into wwwroot/assets
    serve.mjs             static server for the published Blazor wwwroot
    test-v64-fog-host.mjs the failing-first Playwright test
  FogV64Host/
    FogV64Host.csproj     Microsoft.NET.Sdk.BlazorWebAssembly, net10.0,
                          NinePSharp.Server 0.2.5 + NinePSharp.Parser 0.2.5
    Program.cs            Blazor host
    FogHostService.cs     [JSInvokable] Init/Handle/Read/Stats
    wwwroot/index.html    loads blazor, then libv86.mjs, then starts V86
    wwwroot/v64-host.js   fetches kernel/BIOS, wires handle9p to Fog
    wwwroot/assets/       gitignored: staged copies of the table above
```

`wwwroot/assets/` is added to `.gitignore`; the committed
`stage-assets.sh` verifies the SHA-256 values above and copies the files.
`dotnet publish` then includes them in the published site.

### 4.2 Fog side

- `FogHostService.Init()` builds a `NinePDir` root with the empty
  directories and fetches the rootfs files from `/assets/rootfs/...`
  with `HttpClient`, adding them as `NinePFile` nodes.
- It adds `n/host/proof` = `"fog-9p-ok\n"` from C#, not from a file, so
  the proof file is demonstrably Fog's.
- It adds a writable `n/host/fromguest` (or lets the guest create it) so
  the guest can write back.
- It constructs:
  `NinePFSDispatcher(NullLogger<NinePFSDispatcher>.Instance, new FileSystemBackend(root, "/"))`
- `Handle(base64)` parses with `NinePDialect.NineP2000`, dispatches with
  session id `"page"`, serializes the reply with `ISerializable.WriteTo`,
  and returns base64. It counts requests, replies, bytes, and maximum
  time with a request pending.
- `Read(path)` walks the tree with `NinePDir.WalkAsync` and reads the
  file, so the test can see a guest write.
- `Stats()` returns JSON with the assembly/version, request count,
  reply count, pending count and maximum pending age.

The page starts V86 only after `Blazor.start()` and `FogHostService.Init()`
have completed. It fetches the kernel, BIOS and v86 wasm directly
(never through 9P), and passes:

```js
filesystem: {
  handle9p: (req, reply) => {
    fogHandle(req).then(reply, err => { console.error("fog9p", err); });
  },
}
```

The page does not import `extras/harvey/js9p2000.js`. The only 9P
implementation on the page is the .NET one.

### 4.3 The test (must be red first)

`experiments/v64-host/dev/test-v64-fog-host.mjs` (Node + Playwright,
headless Chromium) will:

1. Run `stage-assets.sh` if `wwwroot/assets/harvey.32bit` is missing.
2. `dotnet publish FogV64Host -c Release -o out`.
3. Serve `out/wwwroot` on an ephemeral loopback port.
4. Open the page with a 180 s budget.
5. Wait for the serial console to contain `Halatha / Harvey on v64` and
   `% `.
6. Type `cat /n/host/proof`; assert the serial output contains
   `fog-9p-ok`.
7. Type `echo guest-wrote-this > /n/host/fromguest`; call
   `window.fogHost.read("/n/host/fromguest")`; assert it contains
   `guest-wrote-this`.
8. Assert `window.fogHost.stats.requests > 0`, `pending == 0`, and the
   page's resource list has no `js9p2000.js`.
9. Assert there are no page errors and no guest fault lines
   (`read fault`, `panic:`, `suicide`).
10. On failure, print the last 60 serial lines and the Fog stats.

Run: `cd experiments/v64-host && npm install && npm test`.

Red-first procedure:

- Commit only the test, `package.json`, `stage-assets.sh` and the
  placeholder `serve.mjs` first. There is no `FogHostService.cs` and no
  `wwwroot/index.html`, so the test fails at page load / missing
  `window.fogHost`. This is a real red, but not a very interesting one.
- To make the red meaningful, the first test run can use a staged copy of
  the halatha page as a control in an ignored `assets/baseline/`:
  it boots and reads `/n/host/hb`, but has no `window.fogHost`, so the
  Fog-specific assertions fail. The baseline is not part of the
  experiment; it only proves the environment.
- Then add `FogV64Host` and `wwwroot/index.html` and run the same test
  until green.

Pass means the guest booted entirely from Fog's 9P tree and read a file
that Fog authored, and wrote a file that Fog observed. Fail means the
guest did not boot, did not reach `/n/host`, or the request/response
bridge stalled.

## 5. Risks and what would prove this wrong

- The Blazor -> .NET -> Blazor round trip may be too slow for the boot's
  9P traffic. Mitigation: measure boot time and `maxPendingAge`; if it is
  the only problem, replace base64 with a lower-overhead `[JSExport]` /
  direct wasm call, or move the v86 worker off the page thread. The
  experiment should report the request count and boot time.
- `NinePSharp.FileSystemBackend` may not be safe under the multiple
  outstanding requests that `uj.poll()` and `Cj` can create. The test
  should enable both virtio and, in a second run, ring9p, and should
  assert `pending == 0` at the end. If ring9p exposes a race, the
  experiment has found a real limit.
- The guest may need 9P2000.L or authentication. It does not today:
  `initcode.c` negotiates `VERSION9P`, and the baseline tag is `host9p`
  with 9P2000. The experiment must keep `NinePDialect.NineP2000`.
- A `Tversion`/`Tattach` per mount may confuse a server that assumes one
  session. The console probe already ran two mounts against one
  `FileSystemBackend`; the v64 boot does the same. If it fails, the
  dispatcher needs a session per transport/tag rather than the fixed
  `"page"` id.
- `NinePDir`/`NinePFile` may not support every write the guest performs
  (`wstat`, `remove`, directory create). The minimal test uses create,
  write, read; if the guest's `echo >` needs a mode the tree rejects,
  pre-create the file or add a small `INinePRequestHandler`.
- If the shell prompt is reached but `/n/host` is empty, the fault is in
  the tree construction or the second mount, not in the transport; the
  serial log distinguishes `init: mounted #9/0 at /n/host` from
  `mount failed`.
- The full vps page is not proved by this experiment. It additionally
  needs writable ramfs, pipes, the screen port, the relay and the GEFS
  image. A green serial test says nothing about those.

## 6. Stop point

This step ends here. The next step, after approval, is the red test:
commit `experiments/v64-host/dev/test-v64-fog-host.mjs` and the staging
script with no Fog host implemented, run it, and record the failure. Then
build the Blazor host and the page until that same test passes.

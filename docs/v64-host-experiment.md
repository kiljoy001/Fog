# v64 browser host: can Fog replace wanix's 9P server?

Status: phase 1 and phase 2 milestone 1 run and green. The pages serve a
Fog Kernel `Process` namespace through `FogKernelDispatcher`, with a
browser-only attach policy. Everything below was read from the read-only
checkouts, measured against the baseline, or measured by the committed
end-to-end tests.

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
| Task namespace + `p9p.Serve` | the entire host tree at `/vps` and `/n/host` | a 9P2000 server; the experiment uses Fog's `FogKernelDispatcher` over a Kernel `Process` |
| `ramfs/new` bound at `ram/` and `host/` | writable `/home`, `/tmp`, `/var`, `/n` | writable Fog nodes in the tree; the experiment writes only one pre-created file, so the rest remains follow-up work |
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

## 2. What the Fog-side replacement needs (real Fog path)

The experiment uses Fog's own server path, not NinePSharp's
`FileSystemBackend`:

```text
JSInvokable Handle(base64)
  -> NinePSharp.Parser.NinePParser.parse(NineP2000, bytes)
  -> FogKernelDispatcher.DispatchAsync("page", message, NineP2000, null)
     -> Fog Kernel Process namespace (bind/mount table)
        -> Process.StatAsync/OpenAsync/ReadAsync/DirReadAsync/PWriteAsync
     -> BrowserFogAttachPolicy (the experiment's local-connection policy)
  -> reply is an ISerializable Fog message; serialize it and return base64
```

No `NinePFSDispatcher`, no `FileSystemBackend`, no `NinePDir`/`NinePFile`.

### 2.1 What Fog's session actually supports

`FogSession` (`NinePSharp.Fog.Server/FogSession.cs`) handles:

```text
Tversion Tattach Twalk Topen Tread Tclunk Tstat Twrite Tflush
```

It deliberately does not handle `Tcreate`, `Tremove` or `Twstat`.
That is acceptable for this boot: the staged root files are read-only,
and the guest's one `Tcreate` is for `/mnt/o9` (the optional `#@` bind),
which the baseline JavaScript server also denies. The guest continues
after the `Rerror`, exactly as it does under `basic-v64-harvey.html`.

`Twrite` is supported for an open fid whose `FogOpenFile` carries a write
delegate. The guest's `echo ... > existing` does not need `Tcreate`: the
baseline trace shows it opens the existing file and writes it. The
experiment therefore pre-creates `n/host/fromguest` through the Fog
Kernel process's `CreateAsync`; the guest's `Topen` maps to
`Process.OpenAsync` with `OTRUNC`, and `Twrite` to
`Process.PWriteAsync`. The file is real in the Kernel namespace, not a
parallel in-memory map.

Two hard-coded pieces of the current session need a browser seam:

- `FogSession.Attach` requires `request.Aname == "runtime"`.
  The guest sends `uname=glenda, aname=""` (measured with a logging
  wrapper around the baseline `NineP2000.handle`).
- `FogSession`/`FogNinePDispatcher` take a concrete `FogNodePolicy`,
  whose `Attach` requires an enrolled X.509 certificate and a TLS
  identity.

The additive Fog change is an `IFogAttachPolicy` seam:

```csharp
public interface IFogAttachPolicy
{
    FogPrincipal Attach(string uname, string aname, X509Certificate2? certificate);
    void Check(FogPrincipal principal, X509Certificate2? certificate);
}
```

- `FogNodePolicy` implements it explicitly and keeps the existing
  behavior: `aname` must be `"runtime"`, and the certificate must match
  an enrollment. Its existing `Attach(string, X509Certificate2?)` method
  and all existing callers/tests are unchanged.
- `FogSession` and `FogNinePDispatcher` accept `IFogAttachPolicy`.
  The existing `FogNinePDispatcher(FogFileTree, FogNodePolicy, ...)`
  constructor still works and is used by `FogNodeListener`.
- The experiment's `BrowserFogAttachPolicy` is a new class in the
  experiment. It admits exactly one local page connection:
  - `certificate == null`; a page has no TLS transport, and a non-null
    certificate is rejected rather than silently trusted;
  - `uname` is one of `glenda`, `harvey`, `none` (the guest uses
    `glenda`; the others are accepted for the same local namespace);
  - `aname` is `""` (what the guest sends) or `"runtime"` (Fog's
    internal name), and nothing else;
  - the principal is fixed at `node=browser`, `boot=local`, epoch 1,
    with an all-zero SPKI string; `Check` requires value equality and
    `certificate == null`;
  - it never learns a key from the wire, never consults a certificate
    store, and has no replace/revocation operation.
  It is constructed only by the browser host and is never used by the
  TLS node listener or by any other Fog transport.

Fog's namespace is not the Orleans shared-root layer. In this
repository:

- `NinePSharp.Fog.Namespaces` is the Orleans shared-root layer
  (`FogRootGrain`, `FogSharedRoot`, `FogNamespaceAttachResolver`, ...).
  It built for browser wasm in a throwaway probe, but its runtime is the
  cluster shared-root path, not a process's local namespace.
- Fog's real per-process namespace, with bind and mount, is
  `NinePSharp.Fog.Kernel` (`Process.cs`, `FogKernel.cs`,
  `MountTree.cs`, `NamespaceSyscalls` via `NinePSharp.Namespaces`).
  Its project dependencies are only `NinePSharp.Namespaces` (which
  depends on `NinePSharp`) and `Plan9.Utf`; it has no Orleans.
  `FogKernel.BootAsync` builds the namespace with binds and mounts, and
  the process's namespace is what the guest should be served from.

The browser tree is now a Fog Kernel `Process` namespace, served by
`FogKernelDispatcher` in `NinePSharp.Fog.Server`. The dispatcher maps
9P fids to process paths and open descriptors and calls:

- `Process.StatAsync` for walk/stat, `Process.OpenAsync` for open,
  `Process.PReadAsync`/`DirReadAsync` for read, `Process.PWriteAsync`
  for write, `Process.CreateAsync`/`RemoveAsync`/`WStatAsync` for
  create/remove/wstat and `Process.CloseAsync` for clunk.
- The staged rootfs and host files are created through the process's
  own `CreateAsync`/`WriteAsync`; `n/host` is a `BindAsync` of the host
  directory. The bind/mount table is Fog Kernel's, not a parallel map.
- `FogKernel.BootAsync` builds the process namespace, and
  `BrowserHostConsole`/`BrowserHostNetwork` replace the host console and
  socket-backed network defaults the browser cannot use.

`FogNinePDispatcher`/`FogSession` remain the synchronous
`FogFileTree` path and are still used by Fog's other transports. They
cannot be used for the Kernel namespace here: `FogFileTree` is
synchronous, while the Kernel syscalls are async, and browser wasm
cannot block on a task (`PlatformNotSupportedException: Cannot wait on
monitors on this runtime`). `FogKernelDispatcher` is the async adapter
over the same Kernel namespace. `BrowserFogTree.cs` remains in the
experiment but is no longer referenced by the page.

### 2.2 Build/runtime de-risking

- A throwaway Blazor project referencing `NinePSharp.Fog.Server`
  (which pulls `NinePSharp.Fog` and `NinePSharp.Fog.Thread`) builds for
  `net10.0` browser wasm with zero warnings.
- `NinePSharp.Fog.Kernel` is the process-namespace layer. Its only
  project dependencies are `NinePSharp.Namespaces` and `Plan9.Utf`; no
  Orleans, sockets or TLS in the namespace itself.
- A throwaway Blazor app ran `FogKernel.InMemory`/`BootAsync`, created
  and wrote files through the process, read them back, created and read
  a directory, and `BindAsync`-ed the host tree over `n/host`. All of
  that works in browser wasm. The Kernel's `HostNetwork.System` and
  `HostConsole.System` defaults were not used: the browser host
  supplies `BrowserHostNetwork` (no interfaces, empty resolver) and
  `BrowserHostConsole` (no stdin), because those defaults go to
  `NetworkInterface`/`Dns` and `Console.In`/`Task.Run`.
- Blocking on a Kernel task with `GetAwaiter().GetResult()` fails in
  browser wasm: `PlatformNotSupportedException: Cannot wait on monitors
  on this runtime`. That is why the browser uses the async
  `FogKernelDispatcher`, not the synchronous `FogFileTree` path.
- `NinePSharp.Fog.Namespaces` (the Orleans shared-root layer) also
  builds/restores; it is not the process namespace and is not used by
  the browser page.
- The unmodified halatha baseline `basic-v64-harvey.html` boots in this
  environment to a `% ` prompt. `ls /n/host` shows the JavaScript
  tree's `hb` file.
- The baseline 9P trace is: one `Tversion` (msize 65536), one `Tattach`
  (`uname=glenda`, `aname=""`, `afid=NoFid`), then `Twalk`, `Topen`,
  `Tread`, `Tstat`, `Tclunk`; one `Tcreate` for `mnt/o9` is denied and
  tolerated.
- `dotnet publish` for Blazor warns that the `wasm-tools` workload is
  not installed and publishes unoptimized, but the app loads and runs.
  No workload install is required.

The per-message bridge is:

```csharp
[JSInvokable]
public static async Task<string> Handle(string requestBase64)
{
    var request = Convert.FromBase64String(requestBase64);
    var parsed = NinePParser.parse(NinePDialect.NineP2000, request);
    if (!parsed.IsOk) throw new InvalidOperationException(parsed.ErrorValue.ToString());
    var reply = await Dispatcher.DispatchAsync("page", parsed.ResultValue,
                                               NinePDialect.NineP2000, null);
    var serializable = (ISerializable)reply;
    var bytes = new byte[serializable.Size];
    serializable.WriteTo(bytes);
    return Convert.ToBase64String(bytes);
}
```

and the v86 side is:

```js
filesystem: {
  handle9p(req, reply) {
    fogHandle(req).then(reply, err => console.error("fog9p", err));
  },
}
```

`reply` may be called later; both v86 transports accept that.

## 3. Assets the boot needs

### 3.1 Minimal serial experiment (`basic-v64-harvey.html`)

Source root: `/home/scott/Repo/halatha` (read-only). Sizes and SHA-256:

| asset | size | SHA-256 |
| --- | ---: | --- |
| `v64/lib/libv86.mjs` | 732205 | `abdc014bcebff0d0c32aa6405e7880b1648b63901164616c299c62a4aee4e463` |
| `v64/lib/v86.wasm` | 2908806 | `1c72aff54b58af4d723fad425f36514d16f234e4c5cfcebfe0caf8053792811f` |
| `v64/lib/v86-bochs-vga.js` | 42206 | `fca10a1e560bc8454b0ae2fedb398975e3f7cb8a10d4215a66eb908ece447064` |
| `v64/bios/seabios.bin` | 131072 | `73e3f359102e3a9982c35fce98eb7cd08f18303ac7f1ba6ebfbe6cdc1c244d98` |
| `v64/bios/vgabios.bin` | 36352 | `a4bc0d80cc3ca028c73dafa8fee396b8d054ce87ebd8abfbd31b06b437607880` |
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

## 4. Phase 1: the serial Harvey experiment

### 4.1 Layout

```text
experiments/v64-host/
  Directory.Build.props  stops Fog's root StyleCop props for this subtree
  README.md
  package.json
  dev/
    stage-assets.sh       copies/verifies the read-only halatha assets
    serve.mjs             static server for the published Blazor wwwroot
    test-v64-fog-host.mjs the failing-first Playwright test
  FogV64Host/
    FogV64Host.csproj     Microsoft.NET.Sdk.BlazorWebAssembly, net10.0,
                          ProjectReference -> NinePSharp.Fog.Server
                          PackageReference -> NinePSharp.Parser 0.2.5
    Program.cs            Blazor host (no root component; static JSInvokable)
    BrowserFogAttachPolicy.cs   the one local page connection
    BrowserHostConsole.cs       no terminal stdin for the Kernel
    BrowserHostNetwork.cs       no host sockets/interfaces for the Kernel
    BrowserFogTree.cs           previous in-memory tree, now unused
    FogHostService.cs     [JSInvokable] Init/InitVps/Handle/Stats
    wwwroot/index.html    loads blazor, then libv86.mjs, then starts V86
    wwwroot/v64-host.js   fetches kernel/BIOS, wires handle9p to Fog
    wwwroot/assets/       gitignored: staged copies of the table above
```

`wwwroot/assets/`, `out/` and `node_modules/` are gitignored; the
committed `stage-assets.sh` verifies the SHA-256 values above and copies
the files. `dotnet publish` then includes them in the published site.

### 4.2 Fog side

- `FogHostService.Init` boots `FogKernel.InMemory` with
  `BrowserHostNetwork`, `BrowserHostConsole` and `HostNvram.None`, then
  uses `FogKernel.BootAsync` to build the process namespace. It creates
  `/bin/base/rootfs` through `Process.CreateAsync`, stages the rootfs
  files with `Process.WriteAsync`, and creates `n/host` as a
  `Process.BindAsync` of `/bin/base/host`.
- It adds `n/host/proof` = `"fog-9p-ok\n"` from C#, not from a file, so
  the proof file is demonstrably Fog's namespace.
- It pre-creates `n/host/fromguest`; the guest's `Topen` maps to
  `Process.OpenAsync` with `OTRUNC`, and `Twrite` to
  `Process.PWriteAsync`. `ReadFile(path)` reads the current bytes back
  through the process namespace.
- `BrowserFogAttachPolicy` is passed to
  `new FogKernelDispatcher(process, "/bin/base/rootfs", policy)`.
- `FogHostService.InitVps` does the same for `/bin/base/vps`, with
  `host`, `n/host` (a bind of `host`), `ram` and the host service files.
- Limits: `Sessions=4`, `FidsPerSession=64`, `RequestsPerSession=64`,
  `MessageSize=65560`, `SnapshotBytesPerSession=64 MiB`,
  `SnapshotLifetime=10 min`, `SessionLifetime=1 h`, `Drain=1 s`.
  The guest uses ~50 fids and ~100 reads in the baseline trace.
- `Handle(base64)` parses with `NinePDialect.NineP2000`, dispatches with
  session id `"page"`, serializes the reply with `ISerializable.WriteTo`,
  and returns base64. It counts requests, replies, bytes, and records
  the age of every request from entry to reply.
- `Stats()` returns JSON with the assembly/version, request count,
  reply count, pending count, `maxPendingAgeMs`, `maxRequestMs`, and a
  `pendingRequests` array naming any request still in flight by 9P type,
  tag and age. The page also records `bootMs` from `performance.now()`
  at page start to the first `% ` prompt.

The page starts V86 only after `Blazor.start()` and `FogHostService.Init()`
have completed. It fetches the kernel, BIOS and v86 wasm directly
(never through 9P) and passes the kernel/BIOS as ArrayBuffers so the
test does not depend on HTTP range support. It passes:

```js
filesystem: {
  handle9p: (req, reply) => {
    fogHandle(req).then(reply, err => { console.error("fog9p", err); });
  },
}
```

For `?transport=ring` the same handler is used with `ring: true`; for
the default it is the virtio path. The page does not import
`extras/harvey/js9p2000.js`. The only 9P implementation on the page is
Fog's.

### 4.3 The test (must be red first)

`experiments/v64-host/dev/test-v64-fog-host.mjs` (Node + Playwright,
headless Chromium) runs two phases:

1. Run `stage-assets.sh` if `wwwroot/assets/harvey.32bit` is missing.
2. `dotnet publish FogV64Host -c Release -o out`.
3. Serve `out/wwwroot` on an ephemeral loopback port.
4. Phase `virtio` (`/index.html?transport=virtio`): open with a 180 s
   budget, wait for `Halatha / Harvey on v64` and `% `. Assert the
   serial log contains the `#9/0` mount. Type `cat /n/host/proof`;
   assert `fog-9p-ok`.
5. Still in `virtio`, wait for the prompt, type
   `echo guest-wrote-this > /n/host/fromguest`, and wait for
   `window.fogHost.read("/n/host/fromguest")` to contain
   `guest-wrote-this`. This is the Fog-side read of the guest's write.
6. Phase `ring` (`/index.html?transport=ring`): same boot, mount and
   read assertions, including the same guest write and Fog-side read.
7. For each phase assert `window.fogHost.stats.requests > 0`,
   `pending == 0` after waiting for quiet, no `js9p2000.js` resource,
   no page errors, and no guest fault lines (`read fault`, `panic:`,
   `suicide`). Report request count, boot time and `maxPendingAge`.
   If an assertion ever sees a non-zero `pending`, `pendingRequests`
   names its type, tag and age; the test fails rather than allowing a
   parked request to pass silently.
8. On failure, print the last 60 serial lines and the Fog stats.

The write test uses an existing file because `FogSession` has no
`Tcreate`/`Tremove`/`Twstat`. The baseline guest command is
`echo ... > existing`, which opens the file and writes it rather than
creating it. The experiment does not add a create path to Fog; it only
pre-creates the one file and gives it a `FogOpenFile` write delegate.

Run: `cd experiments/v64-host && npm install && npm test`.

Red-first procedure:

- Commit the test, `package.json`, `stage-assets.sh` and `serve.mjs`
  first, with no `FogV64Host` project. Run the test. It fails at
  `dotnet publish` with "project not found" or at the missing
  `out/wwwroot/index.html`; record that output in
  `dev/red-first.txt`.
- Then add `FogV64Host`, the browser policy and the tree, and run the
  same test until both phases pass.

Pass means the guest booted entirely from Fog Kernel's process namespace
over virtio-9P and over the 9ring, read a file that namespace authored,
and wrote a file whose bytes Fog could read back. Fail means either
transport did not boot, did not reach `/n/host`, did not write, left a
request pending, or the request/response bridge stalled.

### 4.4 Measured result

The red was committed in `dev/red-first.txt`: the test failed because
`FogV64Host` did not exist. After the Kernel namespace adapter, both
transports pass:

```text
PHASE virtio PASS requests=263 bootMs=3486 maxPendingAgeMs=3.2 maxRequestMs=3.2 pending=0 mount="init: mounting #9/0 to /..." write="guest-wrote-this"
PHASE ring   PASS requests=263 bootMs=1965 maxPendingAgeMs=6.7 maxRequestMs=6.7 pending=0 mount="init: mounting #~/host to /..." write="guest-wrote-this"
V64-FOG-HOST PASS
```

`pending` was 0 in both phases after the quiet wait, and
`pendingRequests` was empty. In both transports the guest printed
`fog-9p-ok` after `cat /n/host/proof` and the Fog-side read of
`/n/host/fromguest` returned `guest-wrote-this`, so the root tree and
`/n/host` came from the Fog Kernel process namespace through
`FogKernelDispatcher`, and the guest's `Twrite` reached the same
namespace. The `opened` list includes `boot/boot`, `bin/rc`,
`rc/lib/rcmain`, `n/host/proof`, `n/host/fromguest`, and the guest's
`mnt/o9` files; the Kernel dispatcher supports create/remove/wstat, so
the `#@` path no longer has to be denied.

The ring phase's `/n/host` read is through the root mount: `initcode`
mounts `#~/host` at `/`, and the Kernel tree contains `n/host/proof`.
The second `#9/0` mount is not present on a ring-only v86, as expected.
The virtio phase mounts `#9/0` at `/` and at `/n/host` and reads the same
file.

### 4.5 What this proves and does not prove

Proved:

- `libv86.mjs` unchanged can hand 9P2000 frames to a Blazor wasm host.
- `FogKernelDispatcher` over a `FogKernel` `Process` can serve the root
  tree and `/n/host` for the diagnostic Harvey image.
- Both transports work: virtio-9P `#9/0` and the shared 9ring `#~/host`.
- The guest can read a Fog-authored file and write an existing
  Fog-backed file; the Fog side sees the bytes through the same Kernel
  namespace.
- Fog's browser-wasm server fits in this boot time and latency envelope:
  about 263 requests, ~3.5 s virtio / ~2.0 s ring from navigation to the
  first prompt, and 3-7 ms maximum request age.

Not proved:

- `Tcreate`, `Tremove` or `Twstat` from the phase-1 test;
  `FogKernelDispatcher` has the calls, but the read/write test only
  writes a pre-created file. Milestone 2 exercises them.
- A fully writable host tree (create, remove, wstat) beyond the
  pre-created files; the vps guest does write its `ram/tmp` files.
- Pipes (`usbpipe`), the WISP relay, vps-services, WebUSB, or the
  Orleans shared-root layer.
- Concurrency or throughput beyond this boot. The run is single-page and
  mostly sequential; the ring can issue a few requests at once, but the
  test only records the maximum pending age.

The red-first test and the staging script are the commits before the
host; the host and write path are the commit after this document.

## 5. Phase 2, milestone 1: the GEFS desktop

The full `basic-vm-harvey-vps.html` equivalent is now
`experiments/v64-host/FogV64Host/wwwroot/vps.html` with `vps.js`. It uses
no wanix runtime. The page starts Blazor, calls
`FogHostService.InitVps`, preloads the kernel, the GEFS image and the
BIOS into blob URLs, and constructs `V86` with its own page screen
adapter:

```js
filesystem: { handle9p: ..., ring: true },
screen_container: document.querySelector('#screen'),
graphics_adapter: 'bochs_vga',
initrd: { url: imageBlob },
multiboot: { url: kernelBlob },
cmdline: 'bootargs=local!#9/0 nobootprompt=local gefsroot=1',
memory_size: 1024 * 1024 * 1024,
```

The guest's GEFS/vps init mounts the Fog namespace over the 9ring
(`vps: session mounted at /vps over 9ring`), binds `/vps/host` at
`/n/host`, and starts Rio. The Fog tree for this page contains
`host/`, `n/host`, `ram/{home,tmp,var,n}` and the host service files.
It adds `host/notice` containing `fog-vps-ok\n`; the guest's `bar`
opens and reads it as part of its host-service polling. The test
asserts the Fog-side `opened` list contains `host/notice`, and that
`Stats.reads` is non-zero. No keyboard or mouse is used in milestone 1.

### 5.1 The 470 MiB image

`local/aspera/aspera-vps.gefs` is 469,762,048 bytes but sparse (about
159 MiB on disk after `cp --sparse=always`). The page loads it as one
preloaded blob and hands that blob URL to v86 as `initrd`; v86 copies it
into a 1 GiB guest. This works in the test environment, so milestone 1
does not need a range-request async disk. The cost is the blob plus the
guest RAM in the page; a lower-memory or range-served disk can be a
follow-up if the owner wants to run it on smaller clients.

### 5.2 Measured result

`npm run test:vps` publishes the page, boots it, and reports:

```text
VPS PHASE PASS requests=474 reads=25 bootMs=3706 desktopMs=30755
maxPendingAgeMs=4.4 canvas=1024x768 nonblack=193040
opened=["host/clip/inbox.new","host/clock","host/notice","host/ready","host/time",
"host/usb/devices","ram/n/usb","ram/tmp/usbd.log","ram/tmp/vp98",
"ram/tmp/vp98/w0","ram/tmp/vp98/w0/id","ram/tmp/vp98/w1",
"ram/tmp/vp98/w1/id","ram/tmp/vp98/work","ram/tmp/ygg-start.log","ram/transport"]
V64-FOG-VPS PASS
```

A second run: 512 requests, 27 reads, `bootMs=3136`,
`desktopMs=30169`, `maxPendingAgeMs=5.5`, same canvas and opened set.
`bootMs` is the page time when `vps: browser services at /n/host`
appears; `desktopMs` is the test wall time from navigation to the
first non-blank desktop canvas. The VGA canvas is 1024x768 and the test
requires more than 10,000 sampled non-black pixels; the measured
~193,000 is the Rio desktop. `pending` was 0 after the quiet wait.
The Kernel namespace is writable for the guest's `ram/tmp` files
(`vp98` and the USB log), which the opened list shows.

The page is served by the same Blazor app and the same
`BrowserFogAttachPolicy`; `FogNodePolicy` and Fog's server suite are
unchanged.

### 5.3 The unmodified wanix page on the same machine

To separate Fog's cost from the guest's own boot, I measured
`examples/basic-vm-harvey-vps.html` unmodified from
`/home/scott/Repo/halatha`, in the same Chromium, viewport and static
server setup. The page's status overlay was hidden before sampling so
the measurement is the VGA canvas only. The canvas is 0 non-black until
Rio paints, then jumps to 243,254 sampled non-black pixels. Two runs:

```text
wanix boot (browser services) 4,416 ms / 4,440 ms
wanix Rio start             20,476 ms / 20,584 ms
wanix first non-blank      30,132 ms / 30,201 ms (243,254 px)
```

The Fog page's corresponding runs were `bootMs` 3,706/3,136 ms and
first non-blank `desktopMs` 30,755/30,169 ms. The guest's own Rio boot
is therefore about 30 s on this machine; the Fog 9P path is not adding
the desktop time. If anything, the Kernel/Fog namespace-ready point is
earlier than wanix's `browser services` point in these runs. The
reported 39 s in another run is the guest's boot under that run's load,
not a measured Fog 9P cost.

### 5.4 What milestone 1 proves and does not prove

Proved:

- The GEFS/vps image boots with `gefsroot=1` over the 9ring, with Fog
  serving `#~/host`.
- The GEFS/vps init mounts the Fog tree at `/vps` and reaches `/n/host`.
- A guest program (`bar`) reads a Fog-authored host file
  (`host/notice`); Fog sees 25-27 `Tread` requests and the open.
- libv86's own page screen adapter draws a non-blank 1024x768 Rio
  desktop; no wanix screen port is involved.
- The 470 MiB image can be served as a preloaded blob in this
  environment.

Not proved:

- Keyboard or mouse input (milestone 3).
- Creating, removing or wstatting host files from the guest
  (milestone 2; `FogKernelDispatcher` has the calls, but this test only
  reads and writes a pre-created file).
- Pipes (`usbpipe`), the WISP relay, vps-services, WebUSB, FIDO, IPFS,
  or any of the wanix task namespace machinery.
- That the desktop is fully functional after Rio starts; the test proves
  the frame is drawn and the host read happened, not that every Rio
  operation works.

## 6. Phase 2 milestones 2 and 3: writable host tree and input

### 6.1 Writable host tree

`npm run test:write` boots `vps.html`, asserts the four ram boot errors
are gone, then drives the Rio shell and checks the Fog side after each
step:

```text
mkdir /n/host/m2
cp /n/host/proof /n/host/m2/file
chmod 600 /n/host/m2/file
rm /n/host/m2/file
rm /n/host/m2
```

The test reads `host/m2` with `FogHostService.StatFile` after each step.
Final run:

```text
WRITE PHASE PASS requests=5518 pending=0 mkdir=dir
write="fog-vps-ok" chmod=600 removeFile=true removeDir=true
V64-FOG-WRITE PASS
```

So through the Kernel process the guest can create a directory, create
and write a file, wstat its mode to 0600, remove the file, and remove
the empty directory. The four lines from the pre-Kernel page are
recorded in `dev/red-first-m2.txt`; the current boot has none of them.

### 6.2 Input

`npm run test:input` boots the desktop, injects a click in the bar and a
click in the shell window with `page.mouse`, then injects
`fogVps.key(' touch /n/host/input\n')`. The canvas hash changes at each
click and the guest's `touch` creates `host/input`, which the Fog side
sees:

```text
INPUT PHASE PASS imageRendering=auto canvasRatio=1.3333 stageRatio=1.3333
status=none serial=none mouseHashes=351132201/2284935255/2300555681
requests=2501 pending=0 file={"path":"host/input","mode":438,"dir":false,"length":0}
V64-FOG-INPUT PASS
```

The keyboard helper sends scancodes one make/break pair at a time and
uses a 16-space warm-up to absorb the first keystrokes the window focus
loses. Milestone 3 is a test of the already-working path, not a new
input transport. The input test also types a literal backtick inside a
single-quoted guest path (`touch '/n/host/bt`'`) and verifies the file
exists and the serial panel stayed closed; the page no longer takes a
printable key.

### 6.5 Display quality

`vps.html` now has a full-viewport black `#screen` with a centred
`#stage` constrained by `width: min(100vw, 133.333333vh)` and
`height: min(100vh, 75vw)` plus `aspect-ratio: 4 / 3`. The canvas fills
the stage and forces `image-rendering: auto !important` over libv86's
inline pixelated style. The serial log is a hidden bottom overlay with a
small `serial` button and a `Ctrl+Alt+L` chord; the label is hidden after
load. The input test at 1600x1000 asserts:

```text
imageRendering=auto canvasRatio=1.3333 stageRatio=1.3333
status=none serial=none
```

It also checks that the serial button opens and closes the panel and
that mouse clicks are computed from the canvas rectangle (the bar click
and shell click hashes differ, and the shell command succeeds). A
backtick is not a page shortcut.

### 6.3 Error strings

`FogKernelDispatcher` now returns:

- `SyscallException.Message` for Kernel path/permission/create errors
  (`file does not exist`, `permission denied`, `directory entry not
  found`, ...);
- any other exception's `Message` rather than a generic `unavailable`;
- `denied` only from the attach policy;
- `unsupported 9P message` for an unknown message type, instead of
  claiming a permission failure;
- no pre-emptive "denied" for a directory open; the Kernel decides.

The guest's `rc` now reports the Kernel's error text where one exists.

#### Before VPS (not implemented now)

The raw `error.Message` is acceptable for the local browser page, but a
public Fog server must not leak host paths or internals to a guest.
Before any VPS deployment:

- map Kernel `SyscallException`s to their Plan 9 error strings
  (`Eperm`, `Enonexist`, `Eexist`, `Ebadarg`, ...), not the .NET message
  that names the host path;
- map every other exception to a generic 9P error (`unavailable` or
  `permission denied`);
- keep every error string within `ERRMAX` (128 bytes).

This is deliberately not changed in the browser experiment.

### 6.4 Guest bug: denied Tattach panics Harvey

If the host answers `Tattach` with `Rerror`, Harvey does not report a
mount failure and continue: its boot process panics with an error stack
and dies. The owner observed this against a mid-change build that
refused the attach. This is a guest bug; halatha is not changed. Fog does
not paper over it by accepting every attach: `BrowserFogAttachPolicy`
still admits only its local certificate-less `glenda`/`harvey`/`none`
connection, and `FogNodePolicy` and the server suite are unchanged.

## 7. Risks and what would prove this wrong

- The Blazor -> .NET -> Blazor round trip may be too slow for the boot's
  9P traffic. Measure boot time and `maxPendingAge`; if latency is the
  only problem, replace base64 with a lower-overhead `[JSExport]` /
  direct wasm call, or move v86 to a worker. The experiment reports the
  request count and boot time either way.
- `FogKernelDispatcher` uses the Kernel's async `Process` syscalls.
  Browser wasm cannot block on a task; any path that needs a real
  thread, socket or console shows as `PlatformNotSupportedException`
  or a stalled request. The browser supplies `BrowserHostNetwork` and
  `BrowserHostConsole`; the statistics and serial tail distinguish
  these.
- The ring path requires the kernel to find the `0x9009` multiboot
  region and the guest's `#~` driver to work under v64. The virtio phase
  does not prove the ring; the ring phase is the test.
- Create/remove/wstat are implemented in `FogKernelDispatcher` but are
  not exercised by the phase-1 read/write test; milestone 2 does that.
- Large reads are served through `Process.PReadAsync`; there is no
  FogSession snapshot limit in this path. A Kernel read that fails or
  yields would surface as an `Rerror` or a pending request.
- A `Tversion`/`Tattach` per mount creates and resets a dispatcher
  session; two mounts on the fixed `"page"` session are expected to
  work. If not, the session id must include the v86 tag/transport.
- If the shell prompt is reached but `/n/host` is empty, the fault is in
  how the Kernel root/bind is built, not in the transport; the serial
  log distinguishes the `#9/0` and `#~/host` mount lines.
- The vps desktop frame and host notice read pass, but pipes, the relay,
  vps-services and the rest of the desktop are still unproved.

## 8. Stop point

This step ends here. The next steps are the red test and staging script,
then the Blazor host with Fog's dispatcher/session/tree over virtio and
the 9ring.

## 9. Phase 3: Fog replaces wanix on the public page

Status: specification only (2026-12-10). Owner decision: Fog is halatha's
browser host; wanix is not the target. This section turns §1.4 and §7
into the acceptance plan. Every requirement is **red first**: add the
test, run it against the current page, record the failure, then
implement. Requirements marked *regression* are already green from phase
1/2 and their new tests must fail if the behaviour regresses.

### 9.1 Milestone order

| # | milestone | requirements | exit test |
| --- | --- | --- | --- |
| M0 | 9P boundary and transports (regression) | R0 | existing phase 1/2 tests plus the new transport gate |
| M1 | writable trees | R1, R2 | guest writes/reads/removes in `/home`, `/tmp`, `/var`, `/n`; randomized op sequence matches the model |
| M2 | user drive and keyfile | R3, R4 | OPFS drive bound at `/n/local`; read-after-write and range-read tests; guest walk finds no keyfile bytes |
| M3 | public error boundary and attach policy | R5, R6 | fault-injected Plan 9 error strings, `ERRMAX`, no host paths; attach matrix; Tattach panic recorded as a guest bug |
| M4 | page-side login signing | R7 | signed `halatha-login-v1` challenge accepted and token issued; no `/mnt/factotum` export from Fog; page key never in the guest; Fog dials 9front with dp9ik as itself and binds `/n/{name}`; guest holds no 9front key |
| M5 | login-gated Wisp relay | R8 | no/expired/reused token refused; budget/stream/rate limits; counters survive restart; `wisp://browser` means no network |
| M6 | browser services | R9 | clipboard both ways, upload and download through `host/*/ctl`; names and contents round-trip |
| M7 | dropped wanix pieces, performance and public soak | R10, R11, R12 | no wanix runtime/task/WebUSB pipes; no dev fixtures in the published tree; no published drive clear; import confirms a non-empty drive; drive boot and pending-age gates; login → relay → drive → desktop soak |

M1 and M2 are the first code because every later test needs a writable
tree. M3 comes before any public relay or login work: a public boundary
must not leak host paths. M4 comes before M5 because the relay login is
what M4 signs. M6 and M7 are the page-level integration.

### 9.2 What §1.4 becomes

| §1.4 row | phase-3 requirement |
| --- | --- |
| Task namespace + `p9p.Serve` | R0 (regression: Fog's dispatcher, no wanix task model) |
| `ramfs/new` at `ram/` and `host/` | R1, R2 (writable `/home`, `/tmp`, `/var`, `/n`) |
| `#pipe` at `host/usbpipe-*` | R10 (dropped) |
| `wanix-vm` task/worker | R10 (dropped; plain `libv86.mjs` on the page/worker) |
| screen MessagePort / input | R0 regression (libv86 screen adapter and direct input) |
| WISP relay | R8 |
| `vps-services.js` | R9 |
| diagnostics | R11 (serial timeline and pending-age stats) |

### 9.3 What §7 becomes

| §7 risk | test that proves it |
| --- | --- |
| Blazor ↔ .NET round trip too slow | R11 records boot time, request count, `maxPendingAge`; fails on a pending backlog; the JSExport/worker fallback stays a measured option, not an assumption |
| async `Process` / `PlatformNotSupportedException` | R5 maps it to a Plan 9 error; R11 fails a stalled request |
| ring path unproven by virtio | R0 runs both `ring9p` and `virtio-9P` |
| create/remove/wstat unexercised | R1/R2 include them in the model |
| large reads through `PReadAsync` | R3 range-read counts and R11 large-file reads |
| `Tversion`/`Tattach` session reset | R6 mounts twice and checks the session id |
| empty `/n/host` | R11 asserts the mount diagnostics, not just the shell prompt |
| pipes/relay/vps-services unproved | R8, R9, R10 |

### 9.4 Requirements

#### R0. 9P host tree over Fog (regression)

**Property.** The guest mounts the Fog `Kernel.Process` tree over both
`#9/0` (virtio-9P) and `#~/host` (ring); the tree is the same; the page
does not import or start wanix.

**Red first.** Not applicable: phase 1/2 is green. The new gate is a
regression test: it fails if either transport stops mounting, if the two
trees differ, or if a wanix import appears.

**Test.** `dev/test-v64-fog-vps.mjs` and `dev/test-v64-fog-host.mjs`
already boot both paths; add a transport matrix that reads the same
`host/notice` over each and compares the bytes. The static import scan is
R10.

**Coverage.** Fuzz the 9P parser with random T-messages (Coyote/FsCheck in
`NinePSharp.Fog.Tests`); property: every valid request gets exactly one
tag-correlated reply; mutation (`stryker-config-fog.json`,
`stryker-config-fog-host.json`) must kill dispatcher changes.

#### R1. Writable ram trees

**Property.** `/home`, `/tmp`, `/var` and `/n` are writable ram trees in
the session. Create, write, append, read, stat, remove and directory
listing work; a second guest process sees the first process's writes;
the session starts empty and does not touch the read-only GEFS system
image or any host path.

**Red first.** The experiment writes only one pre-created file (table
1.4); a guest script that creates a directory and a file in each tree
fails today.

**Test.** `dev/test-v64-fog-tree.mjs`: guest `rc` creates
`/home/t`, `/tmp/t`, `/var/t`, `/n/t`, writes a marker, appends, reads it
back, lists it, removes it, and reports the statuses. A second process
(`rc -c 'cat ...' &`) reads while the first holds the file open.

**Coverage.** Property: random sequences of create/write/append/remove
against an in-memory model, replayed in the guest; fuzz file names and
paths (`.`, `..`, empty, UTF-8, long); mutation of the Fog bind/mount
table (`NinePSharp.Fog.Namespaces.Tests`, Stryker) and of the page-side
bind map.

#### R2. Ram tree operations and concurrency

**Property.** Operations are atomic at the 9P level; a read after a write
returns the written bytes; remove of an open file follows Plan 9 (the
name disappears, the open handle remains); concurrent writers do not
corrupt the tree; `wstat`/truncate behave as the guest expects.

**Red first.** No concurrency or `wstat` test exists; the phase-2 test
only writes one pre-created file.

**Test.** Add to `dev/test-v64-fog-tree.mjs`: two guest writers, one
reader, truncate and rename (`mv`), `wstat` mode/time, and a
remove-while-open case. Host side: `NinePSharp.Fog.Namespaces.Tests`
runs the same operations against the process tree.

**Coverage.** Property: parallel randomized sequences with a
linearizability check; fuzz partial writes and short reads; mutation of
the tree node operations.

#### R3. User drive as an OPFS folder at `/n/local`

**Property.** Every boot creates a per-user OPFS folder, served over the
same 9P host tree and bound at `/n/local` (and `/usr/$user` after login);
GEFS remains read-only. The drive has normal file semantics per
halatha-public `dev/PUBLIC-SYSTEM.md` §2: a read after a write returns the
new bytes **before the file is closed**, and a read of a range reads only
that range, not the offset-to-end tail. The drive survives a page reload,
is gone after clearing site data, exports as an archive and imports on a
fresh profile. `navigator.storage.persist()` is requested and the refusal
is shown.

**Red first.** The Fog page does not bind `/n/local` today. The current
`web/fsa` adapter keeps writes in a stream until close and loads a range
from the offset to the end, so the before-close and range-read assertions
fail.

**Test.** `dev/test-v64-fog-drive.mjs`: guest writes `/n/local/a` without
closing, reopens and reads it; writes a 32 MiB pattern, reads 4 KiB at
offset 16 MiB, and the host records how many bytes it asked the backing
file for (must equal the request, not offset-to-end); reload and read
back; export/import on a fresh profile. Instrument `PReadAsync`/the OPFS
adapter with a `bytesRead` counter for the range assertion.

**Coverage.** Property: arbitrary byte patterns, offsets and lengths
round-trip; fuzz file sizes around block boundaries, zero-length reads,
reads past EOF; mutation of the range/stream adapter and of the
`/n/local` bind. C# mutation via Stryker; JS adapter via a deterministic
property loop.

#### R4. Keyfile isolation

**Property.** The page-held keyfile (the key the page uses to sign a
login challenge) lives in a separate OPFS folder outside the tree served
over 9P, is never mounted in the guest, is not under `/n/host`, and
cannot be reached by any bind, symlink or path traversal. Only the page
side (the front site's login signer) reads it. Guest keys are separate:
Harvey's own factotum is in the guest and loads its keys from secstore;
they are not in this file.

**Red first.** No private OPFS root is declared or enforced today: the
page has no handle to a folder outside the served tree, and no guest
bind, mount or `..` path to it is refused. The test asserts that private
root exists and that the guest cannot reach it, so it fails before the
boundary is built.

**Test.** `dev/test-v64-fog-keyfile.mjs`: put a keyfile with known
salt/nonce/ciphertext in the private OPFS root and a canary with the same
markers in the served tree (the canary proves the scanner finds markers);
boot, walk every guest mount, read every file and assert the keyfile
markers are absent and the canary is present; attempt `bind`, `mount` and
`..` paths aimed at the private folder; assert the page's login signer
can still read the keyfile. Export the drive and scan the archive too.

**Coverage.** Property: for every path the guest can name, resolution
does not reach the private folder; fuzz path components and bind
targets; mutation: move the keyfile into the served tree (or expose its
path through the dispatcher) and the test must fail.

#### R5. Before-VPS error-string mapping

**Property.** At the public Fog boundary, a Kernel `SyscallException` is
mapped to the corresponding Plan 9 error string (`Eperm`, `Enonexist`,
`Eexist`, `Ebadarg`, ...), not the .NET message that names a host path;
every other exception becomes a generic `unavailable`/`permission denied`;
every string is at most `ERRMAX` (128) bytes.

**Red first.** The browser experiment deliberately returns
`SyscallException.Message` and the raw exception message (§6.3); the
fault-injection test sees host paths and long messages.

**Test.** `dev/test-v64-fog-errors.mjs` plus dispatcher tests in
`NinePSharp.Fog.Host.Tests`: force each error class (missing file,
permission, exists, bad argument, unsupported operation, unknown
exception) and assert the exact Plan 9 string, the length and the absence
of `/home`, `/tmp`, stack frames and .NET type names.

**Coverage.** Property: for random exceptions the output is in the
allowed set and ≤128 bytes; fuzz long/UTF-8/embedded-newline messages;
mutation of the mapper (Stryker) must be killed.

#### R6. Attach policy and the Harvey Tattach panic

**Property.** Only the permitted local certificate-less
`glenda`/`harvey`/`none` attach is admitted in the experiment; the public
policy admits only authenticated users and never weakens to accept every
attach. Denials are `denied` from the policy, not from a directory open.
The guest bug in §6.4 is recorded: Harvey panics when `Tattach` gets
`Rerror`; the e2e denied-attach case is expected to kill the guest until
the guest is fixed and must not be used as a gate.

**Red first.** Add the denied-attach matrix at the dispatcher/policy
level; the current experiment admits only local connections but has no
public-authenticated case and no explicit panic record.

**Test.** `NinePSharp.Fog.Host.Tests` / `NinePSharp.Fog.Server.Tests`
attach matrix (valid, missing, reused, remote, expired); a marked
`[Fact(Skip="Harvey Tattach panic, see §6.4")]` e2e that records the
panic; a dispatcher-level test that a denied attach returns `Rerror`
without touching the tree.

**Coverage.** Property: every credential in the matrix gets the same
decision at host and server; fuzz anonymous/name/aname combinations;
mutation of `BrowserFogAttachPolicy` and `FogNodePolicy` must be killed.

#### R7. Page-side login signing (not a guest factotum)

**Property.** Fog's page side does not serve `/mnt/factotum` to the
guest. Inside the guest, Harvey's own factotum serves `/mnt/factotum`
from secstore; that is guest-side and separate work. There are no
passwords and no keyfs: the DID replaces them; the page never holds or
asks for a password. The page only signs the `halatha-login-v1`
challenge with the key from the page keyfile (R4) so the login service
can issue a Wisp token. The guest never sees that key, and the page
exports no factotum namespace.

**9front interop (owner decision).** Fog dials the 9front machine,
authenticates with dp9ik as itself, mounts it, and binds the mount into
the user's instance namespace at `/n/{name}`. The guest holds no 9front
key.

**Red first.** The page has no login-signing path today, and the relay
takes no token.

**Test.** `dev/test-v64-fog-login.mjs`: the page signs a challenge, the
login service accepts it and issues a token; reused or expired
challenges are refused; the guest namespace contains no `/mnt/factotum`
export from Fog; a guest walk and scan finds no page key markers. The
guest's own `/mnt/factotum` is not this requirement.

**Coverage.** Property: a token is issued only for a valid signature and
is single-use; fuzz challenge and token bytes; mutation of the signing
gate (accept an unsigned challenge) must be killed.

#### R8. Login-gated Wisp relay

**Property.** `/net` requires a Wisp token from a login. No token, an
expired token or a reused token is refused; per-account daily/monthly
byte budgets close streams and refuse new connects at the limit; open
stream and connection-rate limits apply; port 25, private ranges,
loopback and metadata stay refused; usage is logged per account/session
and counters survive a restart. Without a token the page has no network
and passes `nonet` (`wisp://browser` is not a network).

**Red first.** The relay takes no token today (§4: "today it takes
none"); a no-token connect succeeds, so the gate fails.

**Test.** `dev/test-v64-fog-relay.mjs` with a fake relay/token service:
no token → refused and the page omits the NIC; valid token → connect;
reuse/expiry → refused; budget reached → streams closed and new connects
refused; restart → counters retained; private/loopback/metadata targets
→ refused.

**Coverage.** Property: a token is single-use and a session cannot exceed
its counters; fuzz token bytes, lengths, expiry and stream counts;
mutation of the gate and budget checks must be killed.

#### R9. vps-services: clipboard, upload, download

**Property.** The Fog page serves the same `host/` service files as
`vps-services.js`: `host/clip/text` and `host/clip/inbox.new` carry
clipboard text both ways; `host/uploads/ctl` with `open` invokes the
picker and writes `host/uploads/in` and `host/uploads/<name>`;
`host/downloads/ctl` with `save NAME` writes the picker/download from
`host/downloads/NAME`; failures appear as `error ...` in the ctl file.
The service cannot read or write arbitrary host paths.

**Red first.** The Fog page has no `host/clip`, `host/uploads` or
`host/downloads`; the guest's `cat /dev/snarf` and ctl writes fail.

**Test.** `dev/test-v64-fog-services.mjs`, adapted from halatha-public
`dev/test-clipboard-e2e.mjs`: host clipboard → guest `/dev/snarf`, guest
`/dev/snarf` → browser clipboard; upload and download with stubbed
pickers; empty, unicode, large and multi-line strings; ctl error paths.

**Coverage.** Property: text and bytes round-trip exactly; fuzz file
names and ctl commands (`open`, `save`, malformed, traversal); mutation
of the ctl parser and path join must be killed. No arbitrary host path
may be opened by a crafted name.

#### R10. Dropped: WebUSB pipes and the wanix task model

**Property.** The public page does not import or start wanix, does not
use `<wanix-*>`, a task/worker runtime or a `#pipe`/`host/usbpipe-*`
endpoint. v86 runs as a normal module on the page (or a plain Web
Worker), the screen is libv86's adapter, and input is direct
`keyboard_send_scancodes`/`bus.send`. Boot, display and input do not
depend on any of the dropped pieces. Test fixtures under `host/`
(today `host/ram-tree-test.rc`) are dev-only and must be absent from
the published page. Today `VpsTrees` stages that fixture in every
build; M7 must gate or strip it.

**Drive publication.** The user's drive will hold the device keyfile,
the one plaintext secret. `window.halathaDrive.clear` is dev-only and
must be absent from the published page. Import refuses to replace a
non-empty drive without explicit user confirmation and keeps or backs
up the existing keyfile. `clear` must not swallow OPFS errors. The drive
reload test now includes a guest-side read after reload (`requests=94`),
so that follow-up is removed.

**Red first.** Run the same scan against the wanix `basic-vm-harvey-vps`
page: it contains the wanix elements and `host/usbpipe-*`, so the scan
fails; the Fog page is the green target.

**Test.** Static import/DOM scan in the page test, plus a Playwright boot
that asserts `window.wanix` is absent, no `wanix-*` element exists, and
the guest tree has no `usbpipe` endpoints; existing boot/input tests stay
green. A fixture that imports wanix must fail the scan. A published-tree
scan asserts `host/ram-tree-test.rc` and every other dev fixture in the
test manifest are absent from the published page. The same scan fails if
`halathaDrive.clear` is exported. The drive import test covers a
non-empty drive without confirmation and the keyfile backup; a clear that
throws is surfaced.

**Coverage.** Negative property only; no fuzz. A mutation that adds a
wanix import, a `usbpipe` path, a dev fixture or `halathaDrive.clear` to
the published tree must fail the scan; mutation of the import
confirmation or the clear error path must be killed.

#### R11. Performance, transport and diagnostics

**Property.** Both transports boot the desktop; there is no pending 9P
backlog at idle; `maxPendingAge` stays under the agreed gate (start with
1 s, tighten after measurement); boot time, request count and the
serial/stdio timeline are recorded. Large reads do not copy the tail.
If the only problem is the Blazor round trip, the JSExport/worker
fallback is measured, not assumed.

**Red first.** The experiment records the numbers but has no gate; add
the gate and a large-read case, which the current range adapter fails.

**Test.** Extend `dev/test-v64-fog-vps.mjs` with a pending-age gate, a
32 MiB read, and a transport matrix; record boot time and request count
per run. `NinePSharp.Fog.Host.Tests` covers a slow dispatcher and a
stalled request.

**Coverage.** Property: random concurrent 9P ops leave no pending
request and no reply mismatch; fuzz message sizes around `msize`; mutation
of the pending/tag bookkeeping must be killed.

#### R12. Public-page integration and soak

**Property.** The public page sequence works end to end: page loads →
page-side login signing → relay token → guest boots → writable trees →
OPFS drive at `/n/local` → clipboard/upload/download. The guest's own
`/mnt/factotum` and secstore keys are Harvey's, not Fog's; no page key
material is in the guest; reload keeps the drive; export/import works; a
long soak leaves no pending requests or leaked streams.

**Red first.** No public sequence exists; the experiment boots without
login signing, drive or services.

**Test.** `dev/test-v64-fog-public.mjs`: one Playwright flow covering the
sequence, plus a reload, export/import and a repeated boot/teardown loop.
Reuse the per-requirement tests as assertions rather than duplicating.

**Coverage.** Property: random session order (login before/after boot,
drive reload, login key reload) preserves the invariants; fuzz login and
relay token inputs; mutation of the public policy and the page wiring
must be killed.

### 9.5 Known guest bug: denied Tattach panics Harvey

§6.4 stands. A denied `Tattach` (`Rerror`) makes Harvey panic instead of
reporting a mount failure. Until the guest is fixed:

- test the attach policy at the host and server boundary (R6);
- keep the e2e case skipped with the exact reason and record the panic;
- never weaken the policy to avoid the panic.

### 9.6 Out of scope

- No GEFS image for user data; GEFS stays the read-only system image.
- No WebUSB pipes and no wanix task model (R10).
- No `/mnt/factotum` export from Fog: the guest's own factotum and
  secstore keys are guest-side (Harvey's 9front port).
- No account table in halatha; identity is the `did:9mint` account
  (PUBLIC-SYSTEM §3).

## 10. Fast boot: no NIC means `nonet`

Status: specified here; implementation and test follow on branch
`fast-boot`.

The vps page currently attaches `net_device: { type: 'virtio' }` with no
relay. The guest therefore has `/net/ether0` but no address; `net.rc`
exits `no address`, and the vps init waits its full 15 s for `/net/cs`
and `/net/dns` before Rio. On a host with no usable relay that wait can
never succeed.

Contract, matching halatha `d14d6ba`:

- No `relay` query, `?relay=none`, `?relay=browser`, or
  `?relay=wisp://browser` means the page has no network. It must not
  attach a NIC and must append ` nonet=1` to the guest cmdline.
  `wisp://browser` is not a network: a browser cannot open raw
  connections.
- `?relay=<url>` (any other value) keeps the virtio NIC, passes the URL
  as `net_device.relay_url`, and does not append `nonet`.
- With `nonet` the init skips `net.rc` and the `/net/cs`/`/net/dns`
  wait. With a NIC the new image's `net.rc` writes `/env/netstate`
  (`failed ...` or `ready`) and the init stops on it.

Test: `dev/test-vps-boot-config.mjs` imports `bootConfig` from
`FogV64Host/wwwroot/vps-boot.js` and checks the four no-network forms
plus a real relay URL.

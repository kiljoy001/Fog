#!/usr/bin/env bash
# Stage the read-only halatha assets into the gitignored browser site.
# The source checkout is only read. Existing staged files are overwritten.
set -eu

here=$(cd "$(dirname "$0")" && pwd)
halatha=${HALATHA:-/home/scott/Repo/halatha}
dest="$here/../FogV64Host/wwwroot/assets"

if [ ! -f "$halatha/v64/lib/v86.wasm" ]; then
  echo "stage-assets: no halatha checkout at $halatha (set HALATHA)" >&2
  exit 1
fi

mkdir -p "$dest/v64" "$dest/rootfs/boot" "$dest/rootfs/bin" "$dest/rootfs/rc/lib"

cp "$halatha/v64/lib/libv86.mjs" "$dest/v64/libv86.mjs"
cp "$halatha/v64/lib/v86.wasm" "$dest/v64/v86.wasm"
cp "$halatha/v64/lib/v86-bochs-vga.js" "$dest/v64/v86-bochs-vga.js"
cp "$halatha/v64/bios/seabios.bin" "$dest/v64/seabios.bin"
cp "$halatha/v64/bios/vgabios.bin" "$dest/v64/vgabios.bin"
cp "$halatha/local/harvey/harvey.32bit" "$dest/harvey.32bit"
cp "$halatha/local/harvey/rootfs/boot/boot" "$dest/rootfs/boot/boot"
cp "$halatha/local/harvey/rootfs/boot/init" "$dest/rootfs/boot/init"
cp "$halatha/local/harvey/rootfs/bin/rc" "$dest/rootfs/bin/rc"
cp "$halatha/local/harvey/rootfs/bin/echo" "$dest/rootfs/bin/echo"
cp "$halatha/local/harvey/rootfs/bin/test" "$dest/rootfs/bin/test"
cp "$halatha/local/harvey/rootfs/bin/ls" "$dest/rootfs/bin/ls"
cp "$halatha/local/harvey/rootfs/bin/cat" "$dest/rootfs/bin/cat"
cp "$halatha/local/harvey/rootfs/rc/lib/rcmain" "$dest/rootfs/rc/lib/rcmain"
cp "$halatha/local/aspera/harvey-vps.32bit" "$dest/harvey-vps.32bit"
cp --sparse=always "$halatha/local/aspera/aspera-vps.gefs" "$dest/aspera-vps.gefs"

(
  cd "$dest"
  sha256sum -c - <<'EOF'
abdc014bcebff0d0c32aa6405e7880b1648b63901164616c299c62a4aee4e463  v64/libv86.mjs
1c72aff54b58af4d723fad425f36514d16f234e4c5cfcebfe0caf8053792811f  v64/v86.wasm
fca10a1e560bc8454b0ae2fedb398975e3f7cb8a10d4215a66eb908ece447064  v64/v86-bochs-vga.js
73e3f359102e3a9982c35fce98eb7cd08f18303ac7f1ba6ebfbe6cdc1c244d98  v64/seabios.bin
a4bc0d80cc3ca028c73dafa8fee396b8d054ce87ebd8abfbd31b06b437607880  v64/vgabios.bin
f60d97be75a816edac06b4cd5c4e2b3f95a141c1f1b02b322244706af21f0f89  harvey.32bit
af698bf81daa0230909b9dc2acf6edc204d1d49e82e74e1a8ef367eef70492c5  rootfs/boot/boot
f7523ad29a896cd298fe931d3d66e3d43061a15580450c36865f421f20069571  rootfs/boot/init
91029bdb25cc7d8fb32afa1e348a8565f5600244ba4bfe86f116e1dece214281  rootfs/bin/rc
68b56f6ea0a8a89bfed1c920963e7efbf4772b791c58ccef97c185970da3b29f  rootfs/bin/echo
d43acbcb29d295c63c44db419bd479d021528f3af0b8ac084dc4fe7ee86028eb  rootfs/bin/test
5b2c8391d637dbd1e16db484bb82d44d1d238b7098e45b38efbc8c767f3349a9  rootfs/bin/ls
7c0004731c354d1c9ccda41f27fb185ba9b8def81a5f93dd1a96713b5c7ec3cc  rootfs/bin/cat
c9f01d2f79ab0f9d8590cc438c32e0ae285c4fc252e1f1cde76956c9f2726854  rootfs/rc/lib/rcmain
f946a0a818157a4c40cd40f97d7b9f81548d8285e8d9c192c3f327b4d90dde81  harvey-vps.32bit
d918e38359b3951e3240d26714feeb52f666f52f3ad2b3a5bb6a20c6df485f6b  aspera-vps.gefs
EOF
)

echo "stage-assets: staged $dest"

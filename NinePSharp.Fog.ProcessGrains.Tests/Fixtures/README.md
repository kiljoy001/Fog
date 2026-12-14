# Dis fixtures

`spin.dis`, `readfd3.dis` and `orclose.dis` are compiled from the Limbo sources
beside them with purgatorio-64's `limbo`:

```sh
cd NinePSharp.Fog.ProcessGrains.Tests/Fixtures
/home/scott/Repo/purgatorio-64/Linux/amd64/bin/limbo \
  -I/home/scott/Repo/purgatorio-64/module -o spin.dis spin.b
/home/scott/Repo/purgatorio-64/Linux/amd64/bin/limbo \
  -I/home/scott/Repo/purgatorio-64/module -o readfd3.dis readfd3.b
/home/scott/Repo/purgatorio-64/Linux/amd64/bin/limbo \
  -I/home/scott/Repo/purgatorio-64/module -o orclose.dis orclose.b
/home/scott/Repo/purgatorio-64/Linux/amd64/bin/limbo \
  -I/home/scott/Repo/purgatorio-64/module -o spinwrite.dis spinwrite.b
```

The compiler writes the source's absolute path into the image, so byte-for-byte
identity needs the same checkout path; the code and data are otherwise the same
image wherever it is compiled. As committed:

```
6cbbfb030a0f2ed29dd985477261dd6067a54e4feb8bce0868339a886fef4377  spin.dis
c04b63a425fb7515109f7e73b1e52e422aa1b67810c29890a22e4f166d3c1a58  readfd3.dis
314fb4785d48773fdde835ca69f170d2dc719d46144e90dab043362255e4790b  orclose.dis
828df6013995f500ac2acd30aa9af59d3a7dc0eb7872273486e3ec10fec44dad  spinwrite.dis
```

`spinwrite.dis` appends one byte to `/tmp/once` and then spins, so a
restart after silo death is visible as a second byte. `spin.dis` increments a
counter forever, so only a kill ends it. `readfd3.dis`
reads descriptor 3 (the offset the parent shares in `PG-031`) and prints what it
read. `orclose.dis` creates `/tmp/scratch` with `ORCLOSE` and parks reading
descriptor 0; the kernel removes the file when the process ends.

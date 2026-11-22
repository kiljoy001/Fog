# secstore2: the store's files under Monocypher's primitives

Status: design.

Fog's `auth/secstore`, `auth/secstored` and `auth/secuser` are 9front's, with PAK, AES-CBC
and SHA1. secstore2 keeps their model, a per-user store of files that factotum loads, the
`factotum` file still the text of `key proto=...` lines, and replaces the cryptography:
Argon2id for the key, XChaCha20-Poly1305 for the file, BLAKE2b for the digest. The format
and the rules are the C implementation's, `hellatablet/secstore2`, which builds on Alpine
and 9front; Fog's port must write the same bytes and read the files the C build writes.

This is the store on one machine. The network service, the device-key handshake, the
replication of the store by consensus (the fog-architecture spec's replicated store) and
factotum loading come after it, on top of it.

## Sources

| What | Where |
| --- | --- |
| The format, the store and the command | `hellatablet/secstore2` (`sc2.c`, `store.c`, `sc2os.c`, `secstore2.c`), `hellatablet/docs/SECSTORE2.md` |
| The primitives | Monocypher 4.0.2, `monocypher.c`: `crypto_blake2b*`, `crypto_argon2`, `crypto_chacha20_h`, `crypto_chacha20_djb`, `crypto_poly1305*`, `crypto_aead_lock`, `crypto_aead_unlock`, `crypto_verify16`, `crypto_wipe` |
| BLAKE2b's answers | RFC 7693, appendix A |
| Argon2id's answers | RFC 9106, section 5.3 |
| ChaCha20's and Poly1305's answers | RFC 8439, sections 2.3.2, 2.4.2 and 2.5.2 |
| HChaCha20's and the AEAD's answers | draft-irtf-cfrg-xchacha-03, sections 2.2.1 and A.3.1 |
| The format's answer | `sc2test.c`'s frozen vector |

Monocypher is BSD-2-Clause or CC0, and its notice goes in `THIRD_PARTY_NOTICES.md` with the
port.

`crypto_aead_lock` is XChaCha20-Poly1305 as the draft defines it: HChaCha20 of the key and
the nonce's first 16 bytes gives the subkey, ChaCha20 with the nonce's last 8 bytes gives the
Poly1305 key at block 0 and the stream from block 1, and the tag covers the associated data,
the ciphertext, each padded to 16 bytes, and their two lengths. So the draft's vector checks
the port apart from the C build.

## The format

One file is one blob. Integers are little-endian.

```text
offset  size  field
0       4     magic "SC2\0"
4       1     version = 2
5       1     kdf = 1 (Argon2id)
6       1     aead = 1 (XChaCha20-Poly1305)
7       1     flags = 0
8       4     t (passes)
12      4     m (KiB)
16      4     p (lanes)
20      4     keylen = 32
24      16    salt
40      24    nonce
64      4     plaintext length
68      4     epoch
72      4     revision
76      4     owner length
80      4     name length
84      12    reserved, zero
96      ...   owner, then name
...     ...   ciphertext, then the 16-byte tag
last    32    BLAKE2b-256 of every byte before it
```

- The 96-byte header with the owner and name is the associated data, so a renamed,
  re-versioned or downgraded file fails to open even with its digest made again.
- `master = Argon2id(password, salt, t, m, p, 32)`, and the file's key is
  `BLAKE2b-256("secstore2 file" || master)`, all 14 bytes of the context. (The C build once
  copied only 13, leaving the last letter unhashed; both builds now hash it, and the frozen
  vector is the one made after that fix, so a file sealed before it does not open.)
- The defaults are `t=3`, `m=256 MiB`, `p=1`. A header whose `m` is under 64 MiB or over
  256 MiB, or whose `t` is outside 1 to 64 or `p` outside 1 to 16, or whose `m` is less
  than 8 KiB per lane, is refused before any work.
- A blob's length must be exactly what its header says; the plaintext is at most 8 MiB.
- The digest is compared in constant time, then the tag; the digest is the file's identity
  for sync, never a password check.

## The store

`<root>/<user>/<name>`, the root `$home/lib/secstore2` unless `-d` names another. Names are
`[A-Za-z0-9._-]`, at most 255 bytes, not starting with a dot. The store makes its directories
mode 0700 and its files 0600.

- Every file in a store is under one password. `put` opens the file it replaces, or for a new
  name another file in the store, and refuses if the password does not open it. The new blob
  takes that file's salt, KDF parameters and epoch; replacing a file adds one to its
  revision. Only the first file of an empty store gets a new salt.
- `-e` sets the epoch, but never lower than the replaced file's.
- `passwd` opens every file, then seals every file under one new salt with the epoch and
  revision each one higher, and only then installs them; a wrong password or a failure to
  seal changes nothing. If an install fails, the files already installed are named and the
  rest keep the old password.
- A write goes to `.name.tmp.<pid>`. Plan 9 cannot rename onto a file, so the old file is
  renamed `.name.old`, the new one renamed to the name, and `.name.old` removed. A read whose
  file is missing reads `.name.old`, and the listing shows such a name as the file's, so a
  write cut short between the renames leaves the old file in use, never no file.
- Listings skip dot names; those are the store's own.
- A directory on the way to the store is made only where nothing is; what is there is looked
  at first, since a create over a plain file truncates it, and a file in the way fails with
  "cannot create directory".
- Plaintext, passwords and keys are wiped when they are done with.

Where Fog's port departs from the C build:

- The C build clears `-P` and `-N` from its arguments; a .NET string cannot be wiped, so Fog
  wipes only the password's bytes, and `-P` stays a thing for scripts and tests.
- A file over 8 MiB and 4 KiB is refused as too large when it is read; the C build's doubling
  buffer refuses only past 16 MiB, and then refuses the header instead.

## The command

```text
auth/secstore2 [-d root] [-u user] [-P pass] [-N newpass] [-e epoch] cmd [name]

  list           each file's epoch, revision, sizes and the digest's first 16 bytes
  get name       the plaintext on standard output
  put name       standard input, sealed under the store's password
  verify name    open the file and print its plaintext length
  digest name    the blob's BLAKE2b-256 digest; asks no password
  passwd         every file again under a new password
  init           make the store's directories
```

Passwords are read from `/dev/cons` with `/dev/consctl`'s `rawon`, as secstore reads them. The
first file of a new store, and `passwd`'s new password, are asked for twice. The output, the
messages and the statuses are the C build's.

## Testing

- **The primitives against their published answers.** Every RFC and draft vector in the
  sources, and BLAKE2b's keyed and streamed forms, the AEAD refusing a changed tag, byte of
  ciphertext and byte of associated data, and Argon2id's refusal of bad parameters.
- **The format against the C build.** `sc2test`'s frozen vector, byte for byte; a blob with
  each header field, the owner, the name, the ciphertext, the tag and the digest changed is
  refused; the KDF bounds refused before deriving.
- **The command through Fog's processes**, as secstore's tests run secstore: the scenarios of
  `Secstore2.feature`, which are `test.sh`'s and `test.rc`'s checks.
- **Against the C build on 9front.** `hellatablet/secstore2` built on 9front listed, verified
  and read stores Fog wrote, and wrote stores Fog read. Two of the stores 9front wrote are kept
  in `NinePSharp.Fog.Rc.Tests/Data/sc2`: `c`, alice's store as the C build put it, with the
  digests its `digest` printed, and `passwd`, such a store holding a file Fog put, after the C
  build's `passwd`. `Sc2Tests` opens both with the real Argon2id, and checks that the old
  password no longer opens Fog's file.
- **Mutation.** The new files join `fog-commands-auth` at 100%.

Argon2id over 256 MiB takes seconds, and the gate runs each test under every mutant that
reaches it. The command's tests run with the KDF replaced through an `AsyncLocal` seam, as
`Authsrv.Random` replaces secstore's randomness, deriving a key from the password, salt and
parameters by BLAKE2b; separate tests hold the real derivation to RFC 9106, the format's
vector and the 9front stores, and check the command uses it when no test replaces it. A
fixture store derives once for all its files, since they share one KDF.

## Order of work

1. The primitives: BLAKE2b, ChaCha20 with HChaCha20, Poly1305, the AEAD, Argon2id, and the
   wipe, each with its published answers.
2. The format: the header, deriving, sealing and opening, with the frozen vector and the
   tamper tests.
3. The store and `auth/secstore2`, with the rules above and `Secstore2.feature`.
4. The cross-check with the C build on 9front, both directions.

Each step follows the usual gate: features, then failing tests, then code, with mutation.

## Not in this spec

- `secstored2`, the network service, and the device-key handshake.
- The store replicated by consensus; the fog-architecture spec's replicated store holds it.
- Loading factotum from secstore2, and moving a store from secstore v1.

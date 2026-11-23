# secstore2: the store's files under Monocypher's primitives

Status: design.

Fog's `auth/secstore`, `auth/secstored` and `auth/secuser` are 9front's, with PAK, AES-CBC
and SHA1. secstore2 keeps their model, a per-user store of files that factotum loads, the
`factotum` file still the text of `key proto=...` lines, and replaces the cryptography:
Argon2id for the key, XChaCha20-Poly1305 for the file, BLAKE2b for the digest. The format
and the rules are the C implementation's, `hellatablet/secstore2`, which builds on Alpine
and 9front; Fog's port must write the same bytes and read the files the C build writes.

This is the store on one machine, and the shared store: a user's files kept in the
fog-architecture spec's replicated store, as a name only that user's devices can write. The
network service, the device-key handshake, the consensus itself and factotum loading come
after it, on top of it.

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
| X25519's answers | RFC 7748, sections 5.2 and 6.1 |
| EdDSA's answers | Monocypher's own test vectors, and vectors the C build prints |
| Names owned by keys, mined keys, the work puzzle | ALFIS, `~/Repo/Alfis` at 4427af3 (`src/blockchain/chain.rs`, `src/keystore.rs`, `src/commons/constants.rs`), and `blakeout` 0.3.0 |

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

## The shared store: names owned by device sets

The store on one machine is one person's. Kept in the replicated store for many users, the
plain design fails four ways: every machine holding the store can read every user's
ciphertext and guess passwords offline; the replicated history keeps every old file, so a
changed password does not retire the old one; the owner and name in each header are public;
and nothing stops one user's device writing another user's files. The shared store answers
these the way ALFIS, the name chain of the Yggdrasil network, owns its domains: a user's
store is a name, the keys that made it own it, only its owners can change it, and a name
costs work to make.

Taken from ALFIS:

- A name belongs to its owners' keys; an operation not signed by them is refused when it is
  applied (`can_mine_domain`'s `NotOwned`).
- A key is valid only if its work hash has enough leading zero bits (`KEYSTORE_DIFFICULTY`),
  so keys cost work to make, and a name costs more work again (`DOMAIN_DIFFICULTY`).
- One key makes at most one new name a day (`NEW_DOMAINS_INTERVAL`).
- The chain holds a hash of the name, bound to its owner (`hash_identity`'s identity and
  confirmation), so a name cannot be listed or claimed in front of its owner.

Not taken: ALFIS's mining as consensus and its lottery of block signers (Tendermint orders the
operations), its expiry (a lapsed store would lose a user's keys), its plaintext records (every
file here is ciphertext) and its key file, which `Keystore::save` writes unencrypted.

### Keys

A device has two key pairs: an EdDSA key for signing, Monocypher's `crypto_eddsa`
(edwards25519 with BLAKE2b-512), and an X25519 key for receiving the store key,
`crypto_x25519`. Both are Monocypher 4.0.2's, already in the C build. They are a device's
own, never its Yggdrasil key, its validator key or its factotum keys.

- **The work hash** is Argon2id with `t=1`, `m=2 MiB`, `p=1`, a 32-byte output and the salt
  `"secstore2 work"`. Argon2id rather than ALFIS's Blakeout: both builds have it, RFC 9106
  holds it, and its memory cost is the same 2 MiB as Blakeout's scratchpad.
- **A mined key.** A signing public key is valid only if the work hash of it has at least
  `key_bits` leading zero bits. Making a device's key takes that work once.
- **The work of an operation** is a nonce such that the work hash of the operation's bytes,
  nonce included, has the operation's bits.
- The bits are parameters of the replicated store, changed by consensus. They start at:

  | What | Bits |
  | --- | --- |
  | `key_bits` | 20 |
  | creating a name | 24 |
  | a file put or removed | 12 |
  | an owner change | 0; its signatures are its cost |

### The name and its record

A name's identity is `BLAKE2b-256("secstore2 name" || creator's signing key || salt)`, the
salt 16 random bytes. The rule that applies a create recomputes it from the operation, so no
one can create a name bound to someone else's key. The identity and the salt are kept in the
key file; nothing on the chain says whose name it is.

The record of a name:

- the identity and salt, and the sequence number, one more with each applied operation;
- the owners, at most 16, each a signing key, an X25519 key and a role, `device` or `paper`;
- `m`, the signatures an owner change needs, at least 2;
- for each owner of role `device`, the store key wrapped to its X25519 key;
- the files, each by its file identity: the blob, its revision and its digest.

**The store key** is 32 random bytes made when the name is. It is wrapped to a device by
X25519 between a fresh key and the device's X25519 key, the shared secret hashed with
BLAKE2b-256 under `"secstore2 wrap"` with both public keys, sealing the store key with
XChaCha20-Poly1305. Paper has no wrap: it can never read the store.

**A file** is a secstore2 file with `kdf = 2`: the key is
`BLAKE2b-256("secstore2 shared" || master || store key)`, `master` Argon2id of the password
as before. Reading it takes the password and a device's X25519 secret. A file of `kdf = 1`,
the store on one machine, is unchanged. The header's owner is the name's identity in hex and
its name is the file identity, `BLAKE2b-256` keyed with the store key over the file's name,
in hex, so the chain shows neither whose store it is nor what the file is called. A file is
padded to a multiple of 4 KiB before sealing, so its size says little about what changed.

### Operations

Each operation names the identity, the sequence number it expects and the replicated store's
chain identity, carries its work nonce, and is signed over all of it. It is checked when it is
applied, in consensus order, with the block's agreed time: a wrong sequence number, a missing
or bad signature, or too little work refuses it and changes nothing.

| Operation | Signed by | Also |
| --- | --- | --- |
| create | every owner it lists | the creator's last create was over a day ago |
| put a file | one owner of role `device` | the file's revision is the one expected |
| remove a file | one owner of role `device` | as put |
| change the owners or `m` | `m` owners, at most one of them paper | new wraps for added devices; a removed device's wrap goes and the store key is replaced |

- **Paper is the suspect device.** It is one of the n and signs only owner changes, never
  files; it never signs alone, since `m` is at least 2; and an operation it signs, other
  than the create, must replace it with a new paper key, as a key that has been used is a
  key that has been seen.
- A new store key is wrapped to every remaining device and every file sealed again under it,
  in one operation, so a removed device reads nothing written after.
- A name holds at most 64 files and 8 MiB of padded blobs.
- Reads are not authorized by the chain: any machine holding the store has every blob. The
  secrecy is the store key, wrapped only to the owners' devices, and the password.

### The key file and its backup

A device's secret keys, the name's identity and salt, and the device's role are kept in a
key file, which is a secstore2 file of `kdf = 1` under the user's password, never plaintext.

- **The backup is not optional.** Creating a name or adding a device writes the key file to
  a second place the user names, and does not finish until it is written there and read back.
  A key file copied to another machine makes that machine the same device.
- **The paper key** is a key file printed as words with ALFIS's proquint codec, made when the
  name is created and never written to a machine's disk.
- Losing up to `n - m` owners loses nothing: the rest sign an owner change that replaces
  them. Losing more loses the store; no one, the replicated store's machines included, can
  restore it.

### Where it lives

The name records are files in the replicated store, and an operation is a write to them from
an authenticated session, as the fog-architecture spec has it. The rules above are the
check the store applies to such a write. The consensus port does not exist yet, so the rules
are built and tested first as a deterministic state machine: operations in, records out, the
same everywhere.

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
- **The shared store.** X25519 against RFC 7748; EdDSA against Monocypher's vectors and ones
  the C build prints, and refusing a changed byte of the message, the key or the signature;
  the work hash and mined keys against the C build. The state machine's scenarios: each
  operation applied and refused (wrong sequence, a non-owner's signature, too few
  signatures, too little work, a second create inside a day, paper signing alone or a file,
  paper not replaced, past the quotas), a removed device unable to open what follows, and
  the same operations in the same order giving the same records byte for byte.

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
5. X25519 and EdDSA, ported from Monocypher, with their vectors.
6. The work hash, mined keys and the work of an operation.
7. The key file, its backup and the paper key.
8. The name records and their operations as a deterministic state machine, with `kdf = 2`
   and the store key's wraps.
9. The records in the replicated store, once the consensus port exists.

Each step follows the usual gate: features, then failing tests, then code, with mutation.

## Not in this spec

- `secstored2`, the network service, and the device-key handshake.
- The consensus that orders the shared store's operations; the fog-architecture spec's
  replicated store holds it. This spec gives the check applied to each operation.
- Hiding who writes when, as Monero hides its transactions; the shared store hides names,
  owners and sizes, not the times of writes.
- Loading factotum from secstore2, and moving a store from secstore v1.

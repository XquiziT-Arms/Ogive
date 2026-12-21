# load-history/<sha256>.gz

Format version: 1

The kept bytes of every load version listed in [load-history.md](load-history.md), in the folder `load-history/`
beside the side files. Each copy is the load file's exact bytes, gzipped (RFC 1952), named by the SHA-256 of the
unpacked bytes in lower-case hex: two saves with the same bytes share one copy. A copy whose bytes do not hash to its
name is treated as missing. Ogive never removes a copy.

- In the Your data backups: no (the index is; the copies stay where they are).
- In a load bundle: no.
- In the open-data export: yes, unpacked, as `load-history/<sha256>.grtload`, a load file GMP opens. An import packs
  each one again where it is missing.

## Version history

- Version 1 (round 18): first written.
  - No change since.

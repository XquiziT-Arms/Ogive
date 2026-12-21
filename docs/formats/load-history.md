# load-history.json

Format version: 1

A side file in Ogive's data folder, first written in round 18. Every save of a load: one record per load (named by its link), each version with when it was kept, how (saved, opened, restored, replaced by an import) and the SHA-256 of the file's bytes. The bytes themselves are kept once each, gzipped, as `load-history/<sha256>.gz` beside the side files (see load-history-copies.md).

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/load-history.json`, and as CSV tables under `tables/load-history/`.

## Version history

- Version 1 (round 18): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `HistoryFile` (the file)

| Field | Type |
|---|---|
| `loads` | list of `LoadVersions` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `LoadVersions`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `versions` | list of `LoadVersion` |

A field not listed here is kept as it is.

### `LoadLink`

| Field | Type |
|---|---|
| `path` | text |
| `caliber` | text |
| `bullet` | text |
| `powder` | text |
| `fileName` | text |
| `fingerprint` | text |

A field not listed here is kept as it is.

### `LoadVersion`

| Field | Type |
|---|---|
| `id` | text |
| `saved` | text |
| `hash` | text |
| `bytes` | whole number |
| `how` | text |
| `from` | text |

A field not listed here is kept as it is.

<!-- fields:end -->

# explorer.json

Format version: 1

A side file in Ogive's data folder, first written in round 16. The pressure ceiling you typed for each load on the Explorer sheet, and the goal seek's last question. No result is kept: the finder runs again from the load.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/explorer.json`, and as CSV tables under `tables/explorer/`.

## Version history

- Version 1 (round 16): first written.
  - Round 16's goal seek added `seek` (its question) without a version change; later its unknown fields and an unknown target kind were kept as they are. A file without it reads as no question.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `ExplorerFile` (the file)

| Field | Type |
|---|---|
| `loads` | list of `LoadExplorer` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `LoadExplorer`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `ceiling` | number |
| `seek` | `ExplorerSeek` |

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

### `ExplorerSeek`

| Field | Type |
|---|---|
| `target` | text |
| `velocity` | number |
| `pressure` | number |
| `node` | number |

A field not listed here is kept as it is.

<!-- fields:end -->

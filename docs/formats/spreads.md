# spreads.json

Format version: 1

A side file in Ogive's data folder, first written in round 15. The spreads you entered for each load on the Spreads sheet, with the sample count, the seed and the range day the powder temperature is centred on. No result is kept: the seed gives the same one again.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/spreads.json`, and as CSV tables under `tables/spreads/`.

## Version history

- Version 1 (round 15): first written.
  - `ceiling` was added without a version change: a file without it reads as no ceiling.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `SpreadsFile` (the file)

| Field | Type |
|---|---|
| `loads` | list of `LoadSpreads` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `LoadSpreads`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `charge` | `SpreadInput` |
| `caseVolume` | `SpreadInput` |
| `bulletWeight` | `SpreadInput` |
| `seating` | `SpreadInput` |
| `temperature` | `SpreadInput` |
| `samples` | whole number |
| `seed` | whole number |
| `day` | text |
| `ceiling` | number |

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

### `SpreadInput`

| Field | Type |
|---|---|
| `on` | true or false |
| `sd` | number |

A field not listed here is kept as it is.

<!-- fields:end -->

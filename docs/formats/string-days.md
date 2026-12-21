# string-days.json

Format version: 1

A side file in Ogive's data folder, first written in round 15. For each load, the range day you said a measured string was shot on. A string is named by its sheet's title, which sheet of that title it is, its place on the sheet and its charge mass, as a load file gives no string an id of its own.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/string-days.json`, and as CSV tables under `tables/string-days/`.

## Version history

- Version 1 (round 15): first written.
  - `titleIndex` (which sheet of that title) was added without a version change: a file without it reads as the first sheet of that title.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `StringDaysFile` (the file)

| Field | Type |
|---|---|
| `loads` | list of `LoadStringDays` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `LoadStringDays`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `strings` | list of `StringDay` |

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

### `StringDay`

| Field | Type |
|---|---|
| `sheet` | text |
| `titleIndex` | whole number |
| `charge` | whole number |
| `massKg` | number |
| `day` | text |

A field not listed here is kept as it is.

<!-- fields:end -->

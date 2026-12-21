# manual-loads.json

Format version: 1

A side file in Ogive's data folder, first written in round 28. For each load, the published loads you typed in from your own manuals, to see how GMP's engine compares with them. Your own private copy: Ogive ships none and never puts it in a bundle. Everything is in GMP's base units (kg, m, m/s, bar).

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/manual-loads.json`, and as CSV tables under `tables/manual-loads/`.

## Version history

- Version 1 (round 28): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `ManualLoadsFile` (the file)

| Field | Type |
|---|---|
| `loads` | list of `ManualLoadSet` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `ManualLoadSet`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `rows` | list of `PublishedLoad` |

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

### `PublishedLoad`

| Field | Type |
|---|---|
| `id` | text |
| `source` | text |
| `powder` | text |
| `powderUser` | true or false |
| `chargeKg` | number |
| `barrelM` | number |
| `oalM` | number |
| `velocityMs` | number |
| `pressureBar` | number |

A field not listed here is kept as it is.

<!-- fields:end -->

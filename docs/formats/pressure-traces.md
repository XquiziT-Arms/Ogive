# pressure-traces.json

Format version: 1

A side file in Ogive's data folder, first written in round 44. The strain-gauge traces kept for each load. A trace keeps its samples as a relative reading against time, never as a pressure.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/pressure-traces.json`, and as CSV tables under `tables/pressure-traces/`.

## Version history

- Version 1 (round 44): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `PressureTraceFile` (the file)

| Field | Type |
|---|---|
| `loads` | list of `LoadTraces` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `LoadTraces`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `traces` | list of `TraceRecord` |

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

### `TraceRecord`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `source` | text |
| `imported` | text |
| `chargeKg` | number |
| `note` | text |
| `readingLabel` | text |
| `timeMs` | list of number |
| `reading` | list of number |

A field not listed here is kept as it is.

<!-- fields:end -->

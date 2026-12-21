# range-days.json

Format version: 1

A side file in Ogive's data folder, first written in round 14. The conditions of your days at the range, each maybe linked to a load and to a test plan (by the plan's id).

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/range-days.json`, and as CSV tables under `tables/range-days/`.

## Version history

- Version 1 (round 14): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `RangeDayFile` (the file)

| Field | Type |
|---|---|
| `days` | list of `RangeDay` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `RangeDay`

| Field | Type |
|---|---|
| `id` | text |
| `date` | text |
| `place` | text |
| `airTempC` | number or null |
| `pressurePa` | number or null |
| `pressureKind` | text |
| `humidityPct` | number or null |
| `windSpeedMs` | number or null |
| `windFromDeg` | number or null |
| `ammoTemp` | text |
| `ammoTempC` | number or null |
| `notes` | text |
| `load` | `LoadLink` |
| `plan` | text |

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

<!-- fields:end -->

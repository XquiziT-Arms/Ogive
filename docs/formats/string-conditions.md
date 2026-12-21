# string-conditions.json

Format version: 1

A side file in Ogive's data folder, first written in round 51. For each load, when a measured string was shot (a date and a from/to time, to match an imported weather log) and any conditions you typed for it. A string is named as in string-days.json.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/string-conditions.json`, and as CSV tables under `tables/string-conditions/`.

## Version history

- Version 1 (round 51): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `StringConditionsFile` (the file)

| Field | Type |
|---|---|
| `loads` | list of `LoadStringConditions` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `LoadStringConditions`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `strings` | list of `StringCondition` |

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

### `StringCondition`

| Field | Type |
|---|---|
| `id` | text |
| `sheet` | text |
| `titleIndex` | whole number |
| `charge` | whole number |
| `massKg` | number |
| `date` | text |
| `from` | text |
| `to` | text |
| `airTempC` | number or null |
| `pressurePa` | number or null |
| `pressureKind` | text |
| `humidityPct` | number or null |
| `windSpeedMs` | number or null |
| `windFromDeg` | number or null |
| `ammoTempC` | number or null |

A field not listed here is kept as it is.

<!-- fields:end -->

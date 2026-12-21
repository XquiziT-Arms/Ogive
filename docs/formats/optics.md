# optics.json

Format version: 1

A side file in Ogive's data folder, first written in round 57. Your scopes, their tall-target tests (dialled against measured: the real click factor) and their zero records (date, ammunition lot, load, conditions, the turret's clicks).

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/optics.json`, and as CSV tables under `tables/optics/`.

## Version history

- Version 1 (round 57): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `OpticsFile` (the file)

| Field | Type |
|---|---|
| `scopes` | list of `ScopeRecord` |
| `tests` | list of `TallTargetTest` |
| `zeros` | list of `ZeroRecord` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `ScopeRecord`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `rifle` | text |
| `sightHeightM` | number or null |
| `clickValue` | number or null |
| `clickUnit` | text |
| `factor` | number or null |
| `notes` | text |

A field not listed here is kept as it is.

### `TallTargetTest`

| Field | Type |
|---|---|
| `id` | text |
| `scope` | text |
| `date` | text |
| `distanceM` | number or null |
| `clicks` | number or null |
| `measuredM` | number or null |
| `notes` | text |

A field not listed here is kept as it is.

### `ZeroRecord`

| Field | Type |
|---|---|
| `id` | text |
| `scope` | text |
| `date` | text |
| `rangeM` | number or null |
| `ammoLot` | text |
| `load` | `LoadLink` |
| `elevationClicks` | number or null |
| `windageClicks` | number or null |
| `airTempC` | number or null |
| `pressurePa` | number or null |
| `humidityPct` | number or null |
| `notes` | text |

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

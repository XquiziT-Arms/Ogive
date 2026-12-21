# equipment.json

Format version: 1

A side file in Ogive's data folder, first written in round 47. Your tools as records: scales and their check-weight log, powder thrower tests, two chronographs on the same shots, die and press settings per cartridge, and upkeep tasks counted in rounds. Every mass is in kg and every velocity in m/s; a number not typed is null.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/equipment.json`, and as CSV tables under `tables/equipment/`.

## Version history

- Version 1 (round 47): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `EquipmentFile` (the file)

| Field | Type |
|---|---|
| `scales` | list of `ScaleRecord` |
| `throws` | list of `ThrowTest` |
| `chronos` | list of `ChronoPair` |
| `dies` | list of `DieSet` |
| `upkeep` | list of `UpkeepTask` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `ScaleRecord`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `checkKg` | number or null |
| `everyDays` | whole number or null |
| `toleranceKg` | number or null |
| `checks` | list of `ScaleCheck` |

A field not listed here is kept as it is.

### `ThrowTest`

| Field | Type |
|---|---|
| `id` | text |
| `date` | text |
| `thrower` | text |
| `setting` | text |
| `powder` | text |
| `throwsKg` | list of number |
| `note` | text |

A field not listed here is kept as it is.

### `ChronoPair`

| Field | Type |
|---|---|
| `id` | text |
| `date` | text |
| `nameA` | text |
| `nameB` | text |
| `shots` | list of `ChronoShot` |
| `note` | text |

A field not listed here is kept as it is.

### `DieSet`

| Field | Type |
|---|---|
| `id` | text |
| `cartridge` | text |
| `press` | text |
| `shellHolder` | text |
| `sizerDie` | text |
| `sizerRing` | text |
| `seaterDie` | text |
| `seaterRing` | text |
| `seaterSetting` | text |
| `notes` | text |

A field not listed here is kept as it is.

### `UpkeepTask`

| Field | Type |
|---|---|
| `id` | text |
| `what` | text |
| `task` | text |
| `every` | whole number or null |
| `rounds` | whole number |
| `doneAt` | whole number |
| `doneDate` | text |
| `notes` | text |

A field not listed here is kept as it is.

### `ScaleCheck`

| Field | Type |
|---|---|
| `id` | text |
| `date` | text |
| `readKg` | number or null |
| `note` | text |

A field not listed here is kept as it is.

### `ChronoShot`

| Field | Type |
|---|---|
| `a` | number or null |
| `b` | number or null |

A field not listed here is kept as it is.

<!-- fields:end -->

# matches.json

Format version: 1

A side file in Ogive's data folder, first written in round 73. Your match log: each match (date, place, discipline, conditions as typed, rifle and ammo lot, rounds fired, score and stage notes, misses by cause) and the ammo lots the matches were shot with. A score is text as you typed it.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/matches.json`, and as CSV tables under `tables/matches/`.

## Version history

- Version 1 (round 73): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `MatchFile` (the file)

| Field | Type |
|---|---|
| `matches` | list of `MatchEntry` |
| `lots` | list of `AmmoLot` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `MatchEntry`

| Field | Type |
|---|---|
| `id` | text |
| `date` | text |
| `place` | text |
| `discipline` | text |
| `rifle` | text |
| `ammoLot` | text |
| `roundsFired` | whole number or null |
| `airTempC` | number or null |
| `humidityPct` | number or null |
| `windSpeedMs` | number or null |
| `windFromDeg` | number or null |
| `conditionsNote` | text |
| `score` | text |
| `notes` | text |
| `stages` | list of `MatchStage` |

A field not listed here is kept as it is.

### `AmmoLot`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `loaded` | text |
| `rounds` | whole number or null |
| `notes` | text |
| `load` | `LoadLink` |
| `brassLot` | text |

A field not listed here is kept as it is.

### `MatchStage`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `score` | text |
| `notes` | text |
| `missWind` | whole number |
| `missMe` | whole number |
| `missAmmo` | whole number |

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

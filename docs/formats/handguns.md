# handguns.json

Format version: 1

A side file in Ogive's data folder, first written in round 49. Your handguns (pistol or revolver, barrel length, cylinder gap, notes, a log of plunk tests and feed notes), and for each handgun load the speed you measured, the power factor threshold you typed, the coldest temperature you expect and a log of crimps.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/handguns.json`, and as CSV tables under `tables/handguns/`.

## Version history

- Version 1 (round 49): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `HandgunFile` (the file)

| Field | Type |
|---|---|
| `guns` | list of `Handgun` |
| `loads` | list of `LoadHandgun` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `Handgun`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `kind` | text |
| `barrelM` | number or null |
| `gapM` | number or null |
| `notes` | text |
| `checks` | list of `GunCheck` |

A field not listed here is kept as it is.

### `LoadHandgun`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `velocityMs` | number or null |
| `measuredAtC` | number or null |
| `threshold` | number or null |
| `coldC` | number or null |
| `crimps` | list of `CrimpEntry` |

A field not listed here is kept as it is.

### `GunCheck`

| Field | Type |
|---|---|
| `id` | text |
| `date` | text |
| `kind` | text |
| `result` | text |
| `load` | text |
| `note` | text |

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

### `CrimpEntry`

| Field | Type |
|---|---|
| `id` | text |
| `date` | text |
| `type` | text |
| `diameterM` | number or null |
| `note` | text |

A field not listed here is kept as it is.

<!-- fields:end -->

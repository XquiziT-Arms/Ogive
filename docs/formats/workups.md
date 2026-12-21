# workups.json

Format version: 1

A side file in Ogive's data folder, first written in round 22. Your workups, each linked to a load: the charges of a test plan, the shots fired at each with the pressure signs you saw, the stop rules you set, the charge you picked and the confirmation string. Range mode writes its strings here too. Only what you typed or tapped is kept.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/workups.json`, and as CSV tables under `tables/workups/`.

## Version history

- Version 1 (round 22): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `WorkupFile` (the file)

| Field | Type |
|---|---|
| `workups` | list of `Workup` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `Workup`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `created` | text |
| `load` | `LoadLink` |
| `plan` | text |
| `barrel` | text |
| `rules` | `StopRules` |
| `strings` | list of `WorkupString` |
| `pickedKg` | number or null |
| `checked` | true or false |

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

### `StopRules`

| Field | Type |
|---|---|
| `primer` | text |
| `ejector` | true or false |
| `bolt` | text |
| `expansionMaxM` | number or null |
| `velocityMaxMs` | number or null |
| `modelLimit` | true or false |

A field not listed here is kept as it is.

### `WorkupString`

| Field | Type |
|---|---|
| `id` | text |
| `massKg` | number |
| `confirm` | true or false |
| `day` | text |
| `note` | text |
| `shots` | list of `WorkupShot` |

A field not listed here is kept as it is.

### `WorkupShot`

| Field | Type |
|---|---|
| `velocityMs` | number or null |
| `primer` | text |
| `ejector` | true or false |
| `bolt` | text |
| `expansionM` | number or null |
| `note` | text |

A field not listed here is kept as it is.

<!-- fields:end -->

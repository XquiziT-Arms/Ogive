# lots.json

Format version: 1

A side file in Ogive's data folder, first written in round 34. Your powder and primer lots (a lot number for each jug or box, its dates, how much it held and the stock item it came from), each lot's kept checks against the model, and which lot each measured string of a load was shot with.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/lots.json`, and as CSV tables under `tables/lots/`.

## Version history

- Version 1 (round 34): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `LotsFile` (the file)

| Field | Type |
|---|---|
| `lots` | list of `Lot` |
| `loads` | list of `LoadLots` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `Lot`

| Field | Type |
|---|---|
| `id` | text |
| `kind` | text |
| `product` | text |
| `number` | text |
| `stock` | text |
| `bought` | text |
| `opened` | text |
| `finished` | text |
| `amount` | number |
| `notes` | text |
| `checks` | list of `LotCheck` |

A field not listed here is kept as it is.

### `LoadLots`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `strings` | list of `StringLot` |

A field not listed here is kept as it is.

### `LotCheck`

| Field | Type |
|---|---|
| `id` | text |
| `date` | text |
| `load` | text |
| `strings` | whole number |
| `shots` | whole number |
| `offsetMs` | number or null |
| `devPercent` | number or null |
| `against` | text |
| `againstNumber` | text |
| `diffMs` | number or null |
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

### `StringLot`

| Field | Type |
|---|---|
| `sheet` | text |
| `titleIndex` | whole number |
| `charge` | whole number |
| `massKg` | number |
| `powder` | text |
| `primer` | text |

A field not listed here is kept as it is.

<!-- fields:end -->

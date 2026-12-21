# ammo-labels.json

Format version: 1

A side file in Ogive's data folder, first written in round 32. What the Paper sheet's ammo box labels print besides the load: the label size, whether a QR code goes on, and for each load the loading date, lot, rifle and note you typed and how many labels to print.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/ammo-labels.json`, and as CSV tables under `tables/ammo-labels/`.

## Version history

- Version 1 (round 32): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `AmmoLabelFile` (the file)

| Field | Type |
|---|---|
| `format` | text |
| `qr` | true or false |
| `loads` | list of `LoadLabel` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `LoadLabel`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `date` | text |
| `lot` | text |
| `rifle` | text |
| `note` | text |
| `copies` | whole number |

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

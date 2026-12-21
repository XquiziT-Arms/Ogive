# cast.json

Format version: 1

A side file in Ogive's data folder, first written in round 46. Your alloy log (one entry per casting: the mix, its hardness, how it was cooled, the date, the sized diameter, gas check and lube or powder coat, and the bullet lot its weights go into), the barrel slugs, and the leading notes kept per load.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/cast.json`, and as CSV tables under `tables/cast/`.

## Version history

- Version 1 (round 46): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `CastFile` (the file)

| Field | Type |
|---|---|
| `casts` | list of `CastEntry` |
| `slugs` | list of `CastSlug` |
| `loads` | list of `CastLoad` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `CastEntry`

| Field | Type |
|---|---|
| `id` | text |
| `mix` | text |
| `bhn` | number or null |
| `cooling` | text |
| `date` | text |
| `sizedM` | number or null |
| `slug` | text |
| `gasCheck` | true or false |
| `coat` | text |
| `coatName` | text |
| `bulletLot` | text |
| `notes` | text |

A field not listed here is kept as it is.

### `CastSlug`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `throatM` | number or null |
| `grooveM` | number or null |
| `date` | text |

A field not listed here is kept as it is.

### `CastLoad`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `notes` | list of `LeadingNote` |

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

### `LeadingNote`

| Field | Type |
|---|---|
| `id` | text |
| `date` | text |
| `level` | text |
| `cast` | text |
| `mix` | text |
| `text` | text |

A field not listed here is kept as it is.

<!-- fields:end -->

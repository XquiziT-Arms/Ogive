# db-changes.json

Format version: 1

A side file in Ogive's data folder, first written in round 69. Your choice for each load a database update changed: keep the old data (the load is pinned to it and not listed again until the database changes that entry again) or use the new (the load file was rewritten, the file before it kept in the load history). Each choice keeps the data versions, the entries it was made on, the load-history versions before and after, and GMP's results (muzzle velocity in m/s and peak pressure in bar) with the old and the new data. Nothing is ever written into a load file by this file.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no. A choice is about the database on this computer.
- In the open-data export: yes, byte for byte as `data/db-changes.json`, and as CSV tables under `tables/db-changes/`.

## Version history

- Version 1 (round 69): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `DbChangeFile` (the file)

| Field | Type |
|---|---|
| `choices` | list of `DbChoice` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `DbChoice`

| Field | Type |
|---|---|
| `id` | text |
| `load` | `LoadLink` |
| `choice` | text |
| `made` | text |
| `oldVersion` | whole number |
| `newVersion` | whole number |
| `parts` | list of `DbChoicePart` |
| `beforeHash` | text |
| `afterHash` | text |
| `beforeVersion` | text |
| `afterVersion` | text |
| `oldVelocityMs` | number or null |
| `newVelocityMs` | number or null |
| `oldPressureBar` | number or null |
| `newPressureBar` | number or null |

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

### `DbChoicePart`

| Field | Type |
|---|---|
| `table` | text |
| `key` | text |
| `name` | text |
| `newHash` | text |

A field not listed here is kept as it is.

<!-- fields:end -->

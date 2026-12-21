# your-data.json

Format version: 1

A side file in Ogive's data folder, first written in round 18. The Your data sheet's own settings: how many backups to keep and whether one is made by itself once a day. Never in a backup.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: no (the Your data sheet never backs up its own settings).
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/your-data.json`, and as CSV tables under `tables/your-data/`.

## Version history

- Version 1 (round 18): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `YourDataFile` (the file)

| Field | Type |
|---|---|
| `keepBackups` | whole number |
| `autoBackup` | true or false |
| `schema` | whole number |

A field not listed here is kept as it is.

<!-- fields:end -->

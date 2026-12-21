# bullets.json

Format version: 1

A side file in Ogive's data folder, first written in round 31. Your bullet lots with the measurements of each bullet (weight, base to ogive, bearing surface, overall length), and the seating tools: the comparator offset, the magazine length you type, and how the distance to the lands is measured.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/bullets.json`, and as CSV tables under `tables/bullets/`.

## Version history

- Version 1 (round 31): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `BulletFile` (the file)

| Field | Type |
|---|---|
| `lots` | list of `BulletLot` |
| `tools` | `SeatingTools` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `BulletLot`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `bullet` | text |
| `date` | text |
| `notes` | text |
| `pieces` | list of `BulletPiece` |

A field not listed here is kept as it is.

### `SeatingTools`

| Field | Type |
|---|---|
| `comparatorOffsetM` | number or null |
| `magazineM` | number or null |
| `landsAs` | text |

A field not listed here is kept as it is.

### `BulletPiece`

| Field | Type |
|---|---|
| `no` | whole number |
| `weightKg` | number or null |
| `btoM` | number or null |
| `bearingM` | number or null |
| `lengthM` | number or null |

A field not listed here is kept as it is.

<!-- fields:end -->

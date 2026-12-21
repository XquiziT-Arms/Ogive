# group-stats.json

Format version: 1

A side file in Ogive's data folder, first written in round 42. The Group statistics sheet's choices for each load: which groups are taken together, the shot count the size ranges are drawn for, the ladder's sheet and the charge each of its groups was shot with. The hits stay in the load's own shot group tabs.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/group-stats.json`, and as CSV tables under `tables/group-stats/`.

## Version history

- Version 1 (round 42): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `GroupStatsFile` (the file)

| Field | Type |
|---|---|
| `loads` | list of `LoadGroupStats` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `LoadGroupStats`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `shown` | `GroupPick` |
| `together` | list of `GroupPick` |
| `shots` | whole number |
| `ladderSheet` | text |
| `charges` | list of `GroupCharge` |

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

### `GroupPick`

| Field | Type |
|---|---|
| `sheet` | text |
| `group` | text |

A field not listed here is kept as it is.

### `GroupCharge`

| Field | Type |
|---|---|
| `sheet` | text |
| `group` | text |
| `chargeKg` | number |

A field not listed here is kept as it is.

<!-- fields:end -->

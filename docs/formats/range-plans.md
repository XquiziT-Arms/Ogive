# range-plans.json

Format version: 1

A side file in Ogive's data folder, first written in round 14. Your printable range test plans, each linked to a load. A plan lists only the charges you typed or the ladder you built.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/range-plans.json`, and as CSV tables under `tables/range-plans/`.

## Version history

- Version 1 (round 14): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `PlanFile` (the file)

| Field | Type |
|---|---|
| `plans` | list of `RangePlan` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `RangePlan`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `created` | text |
| `load` | `LoadLink` |
| `source` | text |
| `charges` | list of `PlanCharge` |
| `shots` | whole number |
| `order` | text |
| `seed` | whole number |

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

### `PlanCharge`

| Field | Type |
|---|---|
| `massKg` | number |

A field not listed here is kept as it is.

<!-- fields:end -->

# brass-cases.json

Format version: 1

A side file in Ogive's data folder, first written in round 27. For each brass lot (by its id in brass-lots.json), the cases weighed in the bulk density assistant (empty, struck level with powder, filled with water), and the lot's measurement logs: runout, neck wall and headspace.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/brass-cases.json`, and as CSV tables under `tables/brass-cases/`.

## Version history

- Version 1 (round 27): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `CasesFile` (the file)

| Field | Type |
|---|---|
| `lots` | list of `LotCases` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `LotCases`

| Field | Type |
|---|---|
| `lot` | text |
| `sets` | list of `WeighSet` |
| `logs` | list of `CaseMeasure` |

A field not listed here is kept as it is.

### `WeighSet`

| Field | Type |
|---|---|
| `id` | text |
| `date` | text |
| `cases` | list of `CaseWeight` |

A field not listed here is kept as it is.

### `CaseMeasure`

| Field | Type |
|---|---|
| `id` | text |
| `kind` | text |
| `date` | text |
| `case` | whole number or null |
| `valueM` | number |
| `note` | text |

A field not listed here is kept as it is.

### `CaseWeight`

| Field | Type |
|---|---|
| `number` | whole number |
| `emptyKg` | number or null |
| `powderKg` | number or null |
| `waterKg` | number or null |

A field not listed here is kept as it is.

<!-- fields:end -->

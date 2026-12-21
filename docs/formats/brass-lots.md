# brass-lots.json

Format version: 1

A side file in Ogive's data folder, first written in round 14. Your lots of cases, and which load uses which lot. A load names its lot here, never in its own file.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/brass-lots.json`, and as CSV tables under `tables/brass-lots/`.

## Version history

- Version 1 (round 14): first written.
  - Round 68 added `retired`, `retiredNote` and `rules` (`retireFirings`, `annealEvery`, `trimAtM`, `remindLoose`) to a lot, and `feel` and `day` (and the kinds `measured` and `pocket`) to a log entry, without a version change: a file without them reads as before (no rules, not retired).

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `BrassFile` (the file)

| Field | Type |
|---|---|
| `lots` | list of `BrassLot` |
| `uses` | list of `BrassUse` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `BrassLot`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `maker` | text |
| `cartridge` | text |
| `count` | whole number |
| `bought` | text |
| `notes` | text |
| `events` | list of `BrassEvent` |
| `retired` | text |
| `retiredNote` | text |
| `rules` | `BrassRules` |

A field not listed here is kept as it is.

### `BrassUse`

| Field | Type |
|---|---|
| `lot` | text |
| `load` | `LoadLink` |

A field not listed here is kept as it is.

### `BrassEvent`

| Field | Type |
|---|---|
| `id` | text |
| `kind` | text |
| `date` | text |
| `cases` | whole number or null |
| `lengthM` | number or null |
| `note` | text |
| `feel` | text |
| `day` | text |

A field not listed here is kept as it is.

### `BrassRules`

| Field | Type |
|---|---|
| `retireFirings` | whole number or null |
| `annealEvery` | whole number or null |
| `trimAtM` | number or null |
| `remindLoose` | true or false or null |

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

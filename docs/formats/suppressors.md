# suppressors.json

Format version: 1

A side file in Ogive's data folder, first written in round 72. Your suppressors, each on a rifle, with its mount, length and weight, a dated log (rounds through it, cleanings, first-round shifts) and a cleaning reminder; and for each load which measured strings and shot groups were shot with one on.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/suppressors.json`, and as CSV tables under `tables/suppressors/`.

## Version history

- Version 1 (round 72): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `SuppressorFile` (the file)

| Field | Type |
|---|---|
| `cans` | list of `Can` |
| `loads` | list of `LoadCanTags` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `Can`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `rifle` | text |
| `mount` | text |
| `lengthM` | number or null |
| `weightKg` | number or null |
| `remindRounds` | whole number or null |
| `notes` | text |
| `events` | list of `CanEvent` |

A field not listed here is kept as it is.

### `LoadCanTags`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `strings` | list of `StringTag` |
| `groups` | list of `GroupTag` |

A field not listed here is kept as it is.

### `CanEvent`

| Field | Type |
|---|---|
| `id` | text |
| `kind` | text |
| `date` | text |
| `rounds` | whole number or null |
| `state` | text |
| `velocityMs` | number or null |
| `upMil` | number or null |
| `rightMil` | number or null |
| `note` | text |
| `tag` | text |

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

### `StringTag`

| Field | Type |
|---|---|
| `sheet` | text |
| `titleIndex` | whole number |
| `charge` | whole number |
| `massKg` | number |
| `can` | text |

A field not listed here is kept as it is.

### `GroupTag`

| Field | Type |
|---|---|
| `sheet` | text |
| `titleIndex` | whole number |
| `group` | whole number |
| `can` | text |

A field not listed here is kept as it is.

<!-- fields:end -->

# checklists.json

Format version: 1

A side file in Ogive's data folder, first written in round 66. Your own step lists for a loading session and a range day, and each run of one: the day, the batch and which steps were ticked. A run keeps its own copy of the steps.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/checklists.json`, and as CSV tables under `tables/checklists/`.

## Version history

- Version 1 (round 66): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `ChecklistFile` (the file)

| Field | Type |
|---|---|
| `lists` | list of `Checklist` |
| `runs` | list of `ChecklistRun` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `Checklist`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `kind` | text |
| `created` | text |
| `steps` | list of `ChecklistStep` |

A field not listed here is kept as it is.

### `ChecklistRun`

| Field | Type |
|---|---|
| `id` | text |
| `list` | text |
| `listName` | text |
| `kind` | text |
| `date` | text |
| `batch` | text |
| `load` | `LoadLink` |
| `powder` | text |
| `notes` | text |
| `steps` | list of `RunStep` |

A field not listed here is kept as it is.

### `ChecklistStep`

| Field | Type |
|---|---|
| `id` | text |
| `text` | text |
| `kind` | text |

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

### `RunStep`

| Field | Type |
|---|---|
| `id` | text |
| `text` | text |
| `kind` | text |
| `done` | true or false |

A field not listed here is kept as it is.

<!-- fields:end -->

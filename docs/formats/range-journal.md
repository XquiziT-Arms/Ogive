# range-journal/<workup>.jsonl

Format version: 1

Range mode's crash-safe journal: while a range session runs, every tap appends one line (a JSON object, UTF-8, no
indenting) to `range-journal/<workup id>.jsonl` beside the side files and flushes it to the disk, so a crash or a flat
battery loses at most the tap being written. Reading takes the line with the highest `seq` that reads (a torn line is
skipped). Past 256 KB the file is rewritten as its last line. The file goes once its shots are in `workups.json`, so a
journal on the disk means a session that did not finish.

- In the Your data backups: no.
- In a load bundle: no.
- In the open-data export: yes, byte for byte, as `range-journal/<name>.jsonl`. An import adds a journal only where
  there is none of that name.

## Version history

- Version 1 (round 23): first written.
  - No change since.

## Fields (one line)

<!-- fields:begin -->

### `RangeJournalState` (one line)

| Field | Type |
|---|---|
| `seq` | whole number |
| `workup` | text |
| `name` | text |
| `load` | `LoadLink` |
| `strings` | list of `RangeJournalString` |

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

### `RangeJournalString`

| Field | Type |
|---|---|
| `id` | text |
| `massKg` | number |
| `confirm` | true or false |
| `shots` | list of `WorkupShot` |

A field not listed here is kept as it is.

### `WorkupShot`

| Field | Type |
|---|---|
| `velocityMs` | number or null |
| `primer` | text |
| `ejector` | true or false |
| `bolt` | text |
| `expansionM` | number or null |
| `note` | text |

A field not listed here is kept as it is.

<!-- fields:end -->

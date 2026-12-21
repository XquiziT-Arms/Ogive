# find.json

Format version: 1

A side file in Ogive's data folder, first written in round 48. What you put on records across your data in Find: tags, a colour label and "archived" (hidden from Find and from the other sheets that check it, never deleted: the record stays in its own file, untouched), plus your saved filters. A record is named by the file it lives in (`sheet`: a side file's name, or `load` for a GMP load) and its id there. Nothing is ever written into another side file or a load file.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no. Tags, colours and the archive are how you sort your own data; they stay on this computer.
- In the open-data export: yes, byte for byte as `data/find.json`, and as CSV tables under `tables/find/`.

## Version history

- Version 1 (round 48): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `FindFile` (the file)

| Field | Type |
|---|---|
| `marks` | list of `FindMark` |
| `filters` | list of `SavedFilter` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `FindMark`

| Field | Type |
|---|---|
| `sheet` | text |
| `id` | text |
| `tags` | list of text |
| `colour` | text |
| `archived` | true or false |
| `archivedOn` | text |

A field not listed here is kept as it is.

### `SavedFilter`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `query` | text |
| `sheets` | list of text |
| `tag` | text |
| `colour` | text |
| `withArchived` | true or false |
| `from` | text |
| `to` | text |

A field not listed here is kept as it is.

<!-- fields:end -->

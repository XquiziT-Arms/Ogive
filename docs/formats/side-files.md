# Side files: the rules they all share

Format version: 1

Ogive keeps your own records (brass lots, range days, plans, stock, rifles …) in side files: one JSON file per kind, in
Ogive's data folder, beside `prefs.json`. A side file is never written into a load file (`.grtload`); a load is named in
a side file by its link (see `LoadLink` below), so GMP's load files stay exactly as GMP writes them.

- **Encoding.** UTF-8 JSON, indented, without a byte-order mark. One object at the top.
- **Names.** Field names are camelCase (`retiredNote`). A field that is null or not typed is usually left out.
- **`schema`.** Every file has a `schema` number at the top: the format version of that file. Every kind is at
  version 1 and has been since it was first written; fields added since are listed in each file's version history and
  read as "not there" in an older file.
- **Unknown fields are kept.** A field Ogive does not know (one a newer Ogive wrote) is kept, as it is, in the record
  that held it, and written back unchanged.
- **Units.** Numbers are in GMP's base units unless the field name says otherwise: metres (`…M`), kilograms (`…Kg`),
  metres per second (`…Ms`), bar (`…Bar`), seconds, degrees Celsius (`…C`). Money is a decimal number.
- **Dates.** A day is `yyyy-MM-dd`; a moment is ISO 8601 (`2026-12-07T14:03:00Z` or with an offset).
- **Ids.** A record's `id` is text, unique within its file (Ogive makes GUIDs; any text works).
- **Writing.** Each write goes to a temporary file that replaces the file in one step, and the last good copy is kept
  as `<name>.json.bak`. A file that does not read is renamed beside itself (`<name>.json.damaged-…`) and the `.bak` is
  used, or what still reads of it is kept.
- **Size.** A side file over 16 MB is not read (it is treated as damaged).

## LoadLink

Most kinds name a load with a link object:

| Field | Type | Meaning |
|---|---|---|
| `path` | text | The load file's full path when the record was made. |
| `caliber`, `bullet`, `powder` | text | What the load file said, so a moved file can be found again. |
| `fileName` | text | The file's name without its extension. |
| `fingerprint` | text | A digest of the load's inputs, to tell a copy from a different load. |

## The files

Each kind has its own page, with its fields: ammo-labels, batch-recipes, brass-cases, brass-lots, bullets, cast,
checklists, db-changes, downrange, equipment, explorer, find, group-stats, handguns, load-history, lots, manual-loads,
matches, optics, pressure-traces, range-days, range-hands, range-plans, range-waits, rifles, spreads, stock,
string-conditions, string-days, suppressors, typo-checks, weather-logs, workups and your-data. The other files Ogive writes:
[prefs.md](prefs.md), [load-history-copies.md](load-history-copies.md), [range-journal.md](range-journal.md),
[backups.md](backups.md), [bundles.md](bundles.md) and [open-data.md](open-data.md).

## Version history

- Version 1 (round 14): the side-file store, its schema number, `.bak` and damaged-file handling.
  - Every later kind was added at version 1; no kind has needed a second version.

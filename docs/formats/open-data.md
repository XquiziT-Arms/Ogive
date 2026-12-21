# The open-data folder ("Export everything")

Format version: 1

Your data ▸ Open data ▸ Export everything writes one folder, `Ogive data yyyy-MM-dd HHmmss`, that holds all of Ogive's
data in plain files any computer can read without Ogive: JSON, CSV, text, GMP's own load files, photos and PDFs. It is
written under a `.part` name and renamed when it is whole, so a folder without `.part` is complete.

| Path | Part | What it is |
|---|---|---|
| `READ ME.txt` | `read-me` | What the folder holds, in the language Ogive was in. |
| `manifest.json` | — | Every other file's path, part, size and SHA-256 (below). |
| `data/<name>.json` | `side` | Every side file, byte for byte (see [side-files.md](side-files.md) and each kind's page). The source an import reads. |
| `tables/<name>/<table>.csv` | `table` | The same records as CSV tables, for a spreadsheet (below). For reading: an import never reads them. |
| `settings/prefs.json` | `settings` | Ogive's settings, byte for byte ([prefs.md](prefs.md)). Not imported. |
| `loads/<path>` | `load` | Every load file in the Loads folder and its folders, byte for byte, in the same folders. |
| `linked-loads/<nnn> <name>` | `linked-load` | Load files your records link to outside the Loads folder, byte for byte; `from` in the manifest says where each was. |
| `load-extras/loads/<path>/…`, `load-extras/linked-loads/<name>/…` | `load-notes`, `load-shots`, `load-gallery` | What GMP keeps inside each load, read with GMP's own reader: `notes.txt` (the note tabs), `shots.csv` (the measured shots) and `gallery/<nnn> <name>.<type>` (photos, PDFs and other files of the gallery tabs, as they were stored). For reading. |
| `load-history/<sha256>.grtload` | `history-copy` | Every kept version of a load ([load-history-copies.md](load-history-copies.md)), unpacked: each opens in GMP. |
| `range-journal/<name>.jsonl` | `journal` | Unfinished range sessions ([range-journal.md](range-journal.md)), byte for byte. |
| `gmp-user-database/<table>.xml`, `gmp-user-database/bnp1-powders.json` | `user-database` | GMP's user tables (your own calibers, bullets, powders, guns), byte for byte, as GMP keeps them. |
| `formats/*.md` | `format` | These format pages. |

The database Ogive reads its components from is never exported (it is not your data).

## manifest.json

UTF-8 JSON, camelCase, indented:

| Field | Type | Meaning |
|---|---|---|
| `format` | whole number | This page's format version: 1. |
| `made` | text | When the folder was made, ISO 8601. |
| `ogive` | text | The version of Ogive that made it. |
| `files` | list | Every file but `manifest.json`: `path` (forward slashes, relative to the folder), `part`, `sha256` (lower-case hex), `bytes`, `from` (a linked load's old path; empty otherwise). |

Fields a newer Ogive adds are kept when the manifest is read.

## The CSV tables

One folder per side file. `<name>.csv` holds the file's own fields as one row; every list of records is its own table,
named by its path (`loads.csv`, `loads.versions.csv` …). Each table starts with `row` (1, 2, 3 … within the table);
below the top a table also has `parent_row`, the row of the table above it that the record belongs to. A record inside a
record is spread into columns (`load.path`, `load.caliber`); a list of plain values is one cell, written as JSON. Numbers
are written as the JSON has them (a point for decimals, GMP's base units); `true`/`false` as such. A text cell that a
spreadsheet would run as a formula (starting with `=`, `+`, `-`, `@`, a tab or a carriage return) starts with `'`.
Cells holding a comma, a quote or a line break are quoted (RFC 4180). UTF-8 with a byte-order mark, CRLF line ends.

`shots.csv`: `tab, charge, charge_kg, shot, velocity_m_s, pressure_bar, excluded, note`, one row per shot as GMP stores
it (velocity in m/s, pressure in bar, charge in kg).

## Importing a folder

Your data ▸ Open data ▸ Import a folder checks everything first and writes nothing when a check fails:

- `manifest.json` reads, and its `format` is not newer than this Ogive's (a newer one is refused: update Ogive);
- every `path` is a plain relative path inside the folder (no `..`, no drive, no backslash), listed once;
- every file the import uses is there with the manifest's size and SHA-256 (so a file edited by hand is refused:
  the CSV tables and extras are not checked, as an import does not use them);
- every side file reads as its kind (a side file this Ogive does not know must be a JSON object).

Then, as a backup restore does: a backup of your side files as they are now is made, each side file is written in one
step (the load history's index is merged, so versions kept on this computer stay listed; the Your data sheet's own
settings are written only when there are none), and when a write fails everything written is put back. Load files,
history copies, range journals and GMP's user tables are only ever added: one already there is left alone (a load of
the same name with other bytes comes in beside it under GMP's "Keep both" name; linked loads go into
`Linked loads/` in the Loads folder). Settings are not imported.

The round trip is lossless: exporting and importing into an empty Ogive gives every side file back byte for byte, and
every load, history copy, journal and user table byte for byte.

## Version history

- Version 1 (round 61): first written.

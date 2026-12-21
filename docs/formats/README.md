# Ogive's file formats

Format version: 1

Every file Ogive writes, what is in it and how it has changed. Each page starts with its own `Format version:`, the
number the file itself carries (`schema` in a side file, `format` in the open-data folder), then its version history.
A test (Round61OpenTests) holds these pages to the code: every side file has a page, its version matches, and its field
tables are the C# types' JSON fields (run the tests with `OGIVE_WRITE_FORMATS=1` to write the tables again after a
change; then write the change into the page's version history by hand).

- [side-files.md](side-files.md): the rules every side file shares, and the list of them.
- [prefs.md](prefs.md), [load-history-copies.md](load-history-copies.md), [range-journal.md](range-journal.md),
  [backups.md](backups.md), [bundles.md](bundles.md).
- [open-data.md](open-data.md): the "Export everything" folder and its import.

GMP's own files (`.grtload`, `.gmpload`, the user tables) are GMP's formats: Ogive copies them byte for byte and never
changes their format.

## Version history

- Version 1 (round 61): first written.

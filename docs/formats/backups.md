# backups/ogive-backup-yyyy-MM-dd-HHmmss.zip

Format version: 1

The Your data sheet's dated backups, in the folder `backups/` beside the side files: one plain zip per backup holding
every side file as it was (never `prefs.json`, never `your-data.json`) and `manifest.json`. Two backups made in one second
are told apart by a suffix (`-2`, `-3` …). Every entry is dated 2000-01-01, so the same files make the same zip.

`manifest.json` (camelCase, like a side file):

| Field | Type | Meaning |
|---|---|---|
| `schema` | whole number | 1. |
| `made` | text | When the backup was made, ISO 8601. |
| `files` | list | Each side file: `name`, `sha256` (lower-case hex), `bytes`. |

A restore checks every name, size and hash before it writes anything.

## Version history

- Version 1 (round 18): first written, with `files` from the start.
  - Review 1.7.0 tightened the check (every entry listed, entry count read before the zip is opened); the format did
    not change.

# typo-checks.json

Format version: 1

A side file in Ogive's data folder, first written in round 37. The typo flags you marked "checked, it's right", for each saved load. A mark names the flag's kind and field and the stored text it rested on: it holds while that text is the same.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/typo-checks.json`, and as CSV tables under `tables/typo-checks/`.

## Version history

- Version 1 (round 37): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `TypoChecksFile` (the file)

| Field | Type |
|---|---|
| `loads` | list of `TypoLoadChecks` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `TypoLoadChecks`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `marks` | list of `TypoMark` |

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

### `TypoMark`

| Field | Type |
|---|---|
| `kind` | text |
| `section` | text |
| `name` | text |
| `stamp` | text |
| `date` | text |
| `key` | text (written, not read) |

A field not listed here is kept as it is.

<!-- fields:end -->

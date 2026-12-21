# range-hands.json

Format version: 1

A side file in Ogive's data folder, first written in round 41. How range mode is worked hands-free: the voice (on or off, what it says, how fast), the keys of a number pad or foot pedal, and the cool-down lengths. One file for the computer, not per load.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/range-hands.json`, and as CSV tables under `tables/range-hands/`.

## Version history

- Version 1 (round 41): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `RangeHandsFile` (the file)

| Field | Type |
|---|---|
| `voice` | true or false |
| `sayShots` | true or false |
| `sayStats` | true or false |
| `rate` | whole number |
| `keysSet` | true or false |
| `keys` | list of `HandsKey` |
| `coolShotS` | whole number |
| `coolStringS` | whole number |
| `sayCoolDone` | true or false |
| `schema` | whole number |

A field not listed here is kept as it is.

### `HandsKey`

| Field | Type |
|---|---|
| `action` | text |
| `key` | text |
| `mods` | whole number (0 = None, 1 = Shift, 2 = Alt, 4 = Ctrl, 8 = Meta) |

A field not listed here is kept as it is.

<!-- fields:end -->

# downrange.json

Format version: 1

A side file in Ogive's data folder, first written in round 17. The Downrange sheet's inputs for each load: the sight height, zero and rows, the air and wind, the drag table and BC, and the range day whose powder temperature gives the muzzle velocity. No trajectory is kept: GMP's solver flies it again from the load.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/downrange.json`, and as CSV tables under `tables/downrange/`.

## Version history

- Version 1 (round 17): first written.
  - Round 57 added `scope` (the scope a load's table reads its clicks from) without a version change: a file without it reads as no scope.
  - Round 79 added `aeroJump` (GMP's aerodynamic jump on) and `leftTwist` (the barrel's twist is left-hand) without a version change: a file without them reads as off and right-hand.
  - 13.38.0 added `trued` (a drag trued from the user's own speeds or drops: the table, the value, the method, the date, the drop unit, the muzzle velocity, the points and the range day) and the `drag` value `trued` (fly it) without a version change: a file without it reads as nothing trued, and a `trued` that does not read is dropped (a `drag` of `trued` without one reads as Auto). Nothing trued writes no `trued` field.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `DownrangeFile` (the file)

| Field | Type |
|---|---|
| `loads` | list of `LoadDownrange` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `LoadDownrange`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `sightHeightM` | number |
| `zeroRangeM` | number |
| `rangeStartM` | number |
| `rangeStepM` | number |
| `rangeMaxM` | number |
| `temperatureC` | number |
| `useAltitude` | true or false |
| `pressurePa` | number |
| `altitudeM` | number |
| `humidityPct` | number |
| `windSpeedMs` | number |
| `windFromDeg` | number |
| `drag` | text |
| `bc` | number |
| `day` | text |
| `scope` | text |
| `aeroJump` | true or false |
| `leftTwist` | true or false |
| `trued` | `TruedDrag` |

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

### `TruedDrag`

| Field | Type |
|---|---|
| `drag` | text |
| `value` | number |
| `method` | text |
| `date` | text |
| `unit` | text |
| `muzzleVelocity` | number |
| `points` | list of `TruedPoint` |
| `day` | text |

### `TruedPoint`

| Field | Type |
|---|---|
| `rangeM` | number |
| `value` | number |

<!-- fields:end -->

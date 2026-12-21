# weather-logs.json

Format version: 1

A side file in Ogive's data folder, first written in round 51. The readings of a handheld weather meter, imported from its CSV log. Each import is one log; a reading is a time and what the meter said then. Nothing here came from the internet.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/weather-logs.json`, and as CSV tables under `tables/weather-logs/`.

## Version history

- Version 1 (round 51): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `WeatherLogFile` (the file)

| Field | Type |
|---|---|
| `logs` | list of `WeatherLog` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `WeatherLog`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `imported` | text |
| `readings` | list of `WeatherReading` |

A field not listed here is kept as it is.

### `WeatherReading`

| Field | Type |
|---|---|
| `at` | text |
| `airTempC` | number or null |
| `pressurePa` | number or null |
| `pressureKind` | text |
| `humidityPct` | number or null |
| `windSpeedMs` | number or null |
| `windFromDeg` | number or null |
| `ammoTempC` | number or null |

A field not listed here is kept as it is.

<!-- fields:end -->

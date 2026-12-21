# rifles.json

Format version: 1

A side file in Ogive's data folder, first written in round 21. Your rifles, each with its barrels (length, twist, throat, a round count and a dated log), and which barrel a load is shot in.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/rifles.json`, and as CSV tables under `tables/rifles/`.

## Version history

- Version 1 (round 21): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `RifleFile` (the file)

| Field | Type |
|---|---|
| `rifles` | list of `Rifle` |
| `uses` | list of `BarrelUse` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `Rifle`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `notes` | text |
| `barrels` | list of `Barrel` |

A field not listed here is kept as it is.

### `BarrelUse`

| Field | Type |
|---|---|
| `barrel` | text |
| `load` | `LoadLink` |

A field not listed here is kept as it is.

### `Barrel`

| Field | Type |
|---|---|
| `id` | text |
| `name` | text |
| `lengthM` | number or null |
| `twistM` | number or null |
| `throatM` | number or null |
| `fitted` | text |
| `roundsBefore` | whole number |
| `notes` | text |
| `events` | list of `BarrelEvent` |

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

### `BarrelEvent`

| Field | Type |
|---|---|
| `id` | text |
| `kind` | text |
| `date` | text |
| `rounds` | whole number or null |
| `lengthM` | number or null |
| `note` | text |

A field not listed here is kept as it is.

<!-- fields:end -->

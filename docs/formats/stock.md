# stock.json

Format version: 1

A side file in Ogive's data folder, first written in round 14. Your components on hand (powder, primers, bullets) with what a pack cost, the price of each brass lot, which components a load uses, and a dated log of what "Use stock" took off.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): no.
- In the open-data export: yes, byte for byte as `data/stock.json`, and as CSV tables under `tables/stock/`.

## Version history

- Version 1 (round 14): first written.
  - Round 74 added `buys` to a component (each purchase: `id`, `date`, `price`, `size`, `shop`) and `bought`, `shop` and `spread` to a brass lot's price, without a version change: a file without them reads as no purchases logged.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `StockFile` (the file)

| Field | Type |
|---|---|
| `items` | list of `StockItem` |
| `brass` | list of `StockBrass` |
| `loads` | list of `StockLoad` |
| `log` | list of `StockUse` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `StockItem`

| Field | Type |
|---|---|
| `id` | text |
| `kind` | text |
| `name` | text |
| `onHand` | number |
| `packPrice` | number or null |
| `packSize` | number or null |
| `low` | number or null |
| `notes` | text |
| `buys` | list of `StockBuy` |

A field not listed here is kept as it is.

### `StockBrass`

| Field | Type |
|---|---|
| `lot` | text |
| `packPrice` | number or null |
| `packSize` | whole number or null |
| `firings` | whole number or null |
| `low` | whole number or null |
| `bought` | text |
| `shop` | text |
| `spread` | text |

A field not listed here is kept as it is.

### `StockLoad`

| Field | Type |
|---|---|
| `load` | `LoadLink` |
| `powder` | text |
| `primer` | text |
| `bullet` | text |

A field not listed here is kept as it is.

### `StockUse`

| Field | Type |
|---|---|
| `id` | text |
| `date` | text |
| `rounds` | whole number |
| `load` | text |
| `taken` | list of `StockTaken` |

A field not listed here is kept as it is.

### `StockBuy`

| Field | Type |
|---|---|
| `id` | text |
| `date` | text |
| `price` | number or null |
| `size` | number or null |
| `shop` | text |
| `added` | number or null |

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

### `StockTaken`

| Field | Type |
|---|---|
| `item` | text |
| `kind` | text |
| `name` | text |
| `amount` | number |

A field not listed here is kept as it is.

<!-- fields:end -->

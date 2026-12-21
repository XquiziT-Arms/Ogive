# batch-recipes.json

Format version: 1

A side file in Ogive's data folder, first written in round 26. The batch recipes you saved: each a name, its variation CSV text and its formula lines, as typed. No load and no result is kept.

It follows the rules every side file shares (see [side-files.md](side-files.md)): UTF-8 JSON, field names in camelCase, a `schema` number, unknown fields kept as they are.

- In the Your data backups: yes.
- In a load bundle (.ogivebundle): yes, the records of the bundled load.
- In the open-data export: yes, byte for byte as `data/batch-recipes.json`, and as CSV tables under `tables/batch-recipes/`.

## Version history

- Version 1 (round 26): first written.
  - No field has been added or removed since.

## Fields

Every record may also hold fields a newer Ogive wrote; they are kept as they are. A number left blank is absent or null.

<!-- fields:begin -->

### `BatchRecipesFile` (the file)

| Field | Type |
|---|---|
| `recipes` | list of `BatchRecipe` |
| `schema` | whole number |

A field not listed here is kept as it is.

### `BatchRecipe`

| Field | Type |
|---|---|
| `name` | text |
| `variations` | text |
| `formulas` | text |

A field not listed here is kept as it is.

<!-- fields:end -->

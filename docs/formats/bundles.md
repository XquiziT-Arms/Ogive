# Load bundles (.ogivebundle)

Format version: 1

One file that carries a load to another computer: a plain zip holding the load file byte for byte (`load.grtload` or
`load.gmpload`), the side records that go with it, each in its own side file's shape (`brass-lots.json`,
`range-plans.json` …, only the records of that load), and `manifest.json`. The load's links in a bundle hold only its
file name, never the folders it was in. Every entry is dated 2000-01-01. `manual-loads.json` never travels in a bundle.

`manifest.json` (camelCase):

| Field | Type | Meaning |
|---|---|---|
| `schema` | whole number | 1. |
| `made` | text | When it was made, ISO 8601. |
| `fileName` | text | The load's file name. |
| `sha256`, `bytes` | text, whole number | The load file's SHA-256 (lower-case hex) and size. |
| `parts` | list of text | Every entry's name, the load's first. |
| `files` | list | Each side part: `name`, `sha256`, `bytes`. |

## Version history

- Version 1 (round 18): first written.
  - Review 1.7.0 added `files` without a version change. A bundle made before it opens only when it holds the load
    alone: a side part must be listed in `files` with its size and SHA-256.
  - Later rounds added side parts (range waits, group stats, handguns, cast, conditions, weather, optics, checklists,
    cases, recipes, suppressors, matches); a bundle holding a part this Ogive does not know is refused, as is any entry
    whose name is not one of the fixed names.

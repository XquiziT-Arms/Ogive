# prefs.json

Format version: 1

Ogive's settings for this computer: theme, units, language, the recent loads list, Kolbe's heat loss and covolume, where the
Loads folder is, which lessons are done and so on. It sits in Ogive's data folder beside the side files, but it is not a
side file: its field names are PascalCase (`ReduceMotion`), it has no `schema` number, and it is read leniently
(comments and trailing commas are allowed; a value that does not read is set back to its default, field by field). A
damaged file is kept beside itself as `prefs.json.bad`.

- In the Your data backups: no.
- In a load bundle: no.
- In the open-data export: yes, byte for byte as `settings/prefs.json`, for reading. An import does not bring settings
  in: choose them again on the new computer.

## Version history

- Version 1 (Ogive's first build): `Theme`, `Imperial`, `SafetyAcknowledged`, `Recent`.
  - Fields added since, without a version change, each reading as its default when missing:
    `Bnp1HeatLoss`, `Bnp1Covolume` (Kolbe's options); `HalfNodes` (review of 0.2.0); `AllInputsOpen`;
    `Language` (0.4.0); `ReduceMotion`; `TourDone`; `ChronoDistanceM` (0.7); `ChosenDatabase`; `GroupRings`,
    `GroupRingMm`, `CardPaper`; `LoadsFolder`, `MoveInDone` (moving in); `RangeSunlight` (round 23); `LessonsDone`
    (w51-lessons); `MoneyRegion` (round 74); `EngineWorkers` (round 54); `WindowPlaces`, `WallTiles` (round 64);
    `RecentCommands` (round 75); `EasyRead`, `WideSpacing`, `BigTargets`, `ChartTables` (round 59).
    Master's side, merged in the late merge: `DownrangeClock` (round 20); `TextScale`, `ResultTiles`, `PanelOrder`,
    `HiddenPanels`, `InspectorRight`, `Layouts`, `KeyOverrides`, `FavPowders`, `FavBullets` (round 29, Make it yours).
    `ModelAllTabs` (round 79 as `ModelPerTab`, "Model applies to"; since 13.12.1 only All load tabs is written and `ModelPerTab` is no longer read); `VerifyNotice` (round 82, the note about the "user verified" boxes; on
    when missing). `DbFiltersRemember`, `DbFilters` (13.18.0, "Remember my settings" for Your entries' filters; the
    filters are read only with `DbFiltersRemember`, and a key or group that makes no sense is left out). `UpdateAuto`,
    `UpdateAsked`, `UpdateLastCheck`, `UpdateShownVersion` (13.21.0, the update check: on or off, whether the start
    has asked, the last check in Unix seconds, and the newer version last shown; a shown version over 40 characters or
    with control characters reads as none). `UnitChoices` (each unit its own switch: unit rows `length`, `weight`,
    `density` (13.24.0, Pc and Pcd; before, they went with `weight`), `velocity`, `pressure`, `energy`,
    `temperature`, `capacity`, `gunweight`, `recoil`, `range`, true for imperial, kept only where a row differs from
    `Imperial`; `capacity` is there only when false, cm³. Missing or empty: every row as `Imperial`, with the case
    capacity in grains of water. A row Ogive does not know is left out). `UnitFields` (13.24.0, each field its own
    unit, set by clicking the unit beside a value: the field's key, its name in the load such as `mc` for the charge,
    to a unit symbol GMP knows, such as `grain`, `g`, `mm`, `in`, `kg/m3`, `lb/ft3`; put over the rows and
    `Imperial`, which leave it alone. Display only: the values are stored as they always are. Missing or empty: every
    field as its row. An unknown unit, an empty key or a key over 40 characters is left out, and at most 200 are kept).
    `ImportDevice` (review of 13.22.0, the chronograph the Import sheet last read, by its name such as `MagnetoSpeed`;
    missing, over 40 characters or a name Ogive does not know: Caldwell, the first).
  - No longer written or read since 13.5.1: `Bnp1Model` and `CompareGordon`. Ogive always starts in Gordon's model.
  - `SafetyAcknowledged` went in the final review before 0.1's release; an old file that has it still reads (the
    field is skipped).
  - Fields Ogive does not know are skipped, not kept (settings are not records of yours).

## Fields

<!-- fields:begin -->

### `Prefs` (the file)

| Field | Type |
|---|---|
| `Theme` | text |
| `Imperial` | true or false |
| `UnitChoices` | map of text to true or false |
| `UnitFields` | map of text to text |
| `Bnp1HeatLoss` | number |
| `Bnp1Covolume` | true or false |
| `ModelAllTabs` | true or false |
| `VerifyNotice` | true or false |
| `HalfNodes` | true or false |
| `AllInputsOpen` | true or false |
| `Language` | text |
| `ReduceMotion` | true or false or null |
| `TourDone` | true or false |
| `UpdateAuto` | true or false |
| `UpdateAsked` | true or false |
| `UpdateLastCheck` | whole number or null |
| `UpdateShownVersion` | text |
| `LessonsDone` | list of text |
| `ChronoDistanceM` | number or null |
| `ImportDevice` | text |
| `ChosenDatabase` | text |
| `LoadsFolder` | text |
| `MoveInDone` | true or false |
| `GroupRings` | true or false |
| `GroupRingMm` | number |
| `CardPaper` | text |
| `DownrangeClock` | true or false |
| `RangeSunlight` | true or false |
| `MoneyRegion` | text |
| `EngineWorkers` | whole number |
| `RecentCommands` | list of text |
| `LibraryOpen` | list of text |
| `LoadsFolderOpen` | true or false or null |
| `EasyRead` | true or false |
| `WideSpacing` | true or false |
| `BigTargets` | true or false |
| `ChartTables` | true or false |
| `Recent` | list of `RecentLoad` |
| `WindowPlaces` | list of `ScreenSetupPlaces` |
| `WallTiles` | list of text |
| `TextScale` | number |
| `ResultTiles` | list of text |
| `PanelOrder` | list of text |
| `HiddenPanels` | list of text |
| `InspectorRight` | true or false |
| `Layouts` | list of `ScreenLayout` |
| `KeyOverrides` | map of text to text |
| `FavPowders` | list of text |
| `FavBullets` | list of text |
| `DbFiltersRemember` | true or false |
| `DbFilters` | map of text to list of text |

### `RecentLoad`

| Field | Type |
|---|---|
| `Path` | text |
| `Title` | text |
| `Caliber` | text |
| `Bullet` | text |
| `Powder` | text |
| `ChargeKg` | number |
| `VelocityMs` | number |
| `PressureBar` | number |
| `MaxAllowedBar` | number |
| `Spark` | list of number |
| `Opened` | date and time (ISO 8601) |

### `ScreenSetupPlaces`

| Field | Type |
|---|---|
| `Setup` | text |
| `Places` | map of text to `WindowPlace` |

### `ScreenLayout`

| Field | Type |
|---|---|
| `Name` | text |
| `Tiles` | list of text |
| `PanelOrder` | list of text |
| `HiddenPanels` | list of text |
| `InspectorRight` | true or false |
| `TextScale` | number or null |

### `WindowPlace`

| Field | Type |
|---|---|
| `X` | whole number |
| `Y` | whole number |
| `Width` | number |
| `Height` | number |
| `FullScreen` | true or false |

<!-- fields:end -->

# Ogive changelog

Newest first.

## 13.40.1 (beta)

- Built on GMP 1.1.90. ShotMarker: a .tar backup whose strings list their shots directly, with no groups, now
  imports: each string's record shots become its charge and its shot group, and the shots marked as sighters are left
  out. The ShotMarker view on Group statistics reads such files the same way.
- Shot groups: a shot group sheet that a Gordon's file names <ShotGroup> (capital letters) shows like any other sheet.
- The engine is unchanged, so every result stays the same.

## 13.40.0 (beta)

- Built on GMP 1.1.88. ShotMarker import: "Import chronograph readings…" on the Measured page reads ShotMarker
  exports (the .csv shot log and the .tar backup) as GMP does. Each string with velocities becomes a measured charge
  and gets its own shot group tab with the target and the shots; every line of the string's note shows.
- ShotMarker on Group statistics: open an export (read only) to see, per string, each shot's velocity against its
  vertical impact with a least-squares line, its slope (in per 100 fps, or mm per m/s), r² and the shot count. Below
  8 shots or with r² under 0.3 it says plainly that the string shows no clear link. A table lists each shot's
  velocity, vertical impact, yaw and pitch, with the mean and SD of yaw and pitch (from the .csv shot log).
- Shot groups: the row of sheets scrolls with a scroll bar that stays in sight once there are more sheets than fit,
  and the sheet shown is scrolled into sight.
- The engine is unchanged, so every result stays the same.

## 13.39.1 (beta)

- Built on GMP 1.1.84. Measurements: each charge's summary setting is read where Gordon's keeps it, so old Gordon's
  files show each charge's summary the way Gordon's does.
- LabRadar LX: series files from newer firmware (no units row under the header) now import.
- The engine is unchanged, so every result stays the same.

## 13.39.0 (beta)

- Load ranking: Group statistics in ladder mode ranks the ladder's charges by how steady they shot. Each charge's
  mean radius, its vertical spread and the vertical spread its velocity SD adds (from the Downrange sheet's solver)
  are put as one length at a target distance and added root-sum-square, with a 90 % range from the shot counts.
  Charges whose ranges overlap the first show as "Can't tell apart", and then no charge is named. Weights can be set
  by hand instead (a flat stretch included), with a way back to the distance-based score. It ranks only the loads you
  tested and gives no charge advice. The target and the weights are kept per load in group-stats.json. The engine is
  unchanged.

## 13.38.1 (beta)

- Built on GMP 1.1.79; About shows GMP engine 1.1.79. A load whose BC was trued in GMP keeps its trued BC when Ogive
  opens and saves it. Results are unchanged.

## 13.38.0 (beta)

- True the BC: a new card on the Downrange sheet finds the BC that matches your own shots, from speeds at two or
  more distances (a chronograph near the muzzle and a second one or a radar further out) or from drops measured past
  the zero (MOA, mil, inches or cm), in the sheet's air and wind (a range day's too). With the bullet's shape chosen
  it trues a factor on the shape curve's drag. One point is matched exactly, several by least squares. Keep it stores
  the value with the load's downrange settings, marked trued with the date and method, as a new drag choice, Trued;
  the load's BC and the database are never changed, and Auto, G1, G7 and Shape fly exactly as before. A drop truing
  also takes in any error in the muzzle velocity, the zero or the scope's clicks, so get the muzzle velocity right
  first. Suggested by Scotty-B.

## 13.37.0 (beta)

- Built on GMP 1.1.78; About shows GMP engine 1.1.78. GMP 1.1.78's change is to GMP's own report designer, which
  Ogive doesn't use; Ogive's workup report prints as before. Results are unchanged.

## 13.36.0 (beta)

- Caldwell app .csv import: Import on the Measure page now reads the .csv the current Caldwell app exports (one
  header row naming the columns, as from a VelociRadar), also when the file is dropped on Ogive. One series per
  string, named as in the app, shots in shot order, velocities from the m/s column (else ft/s); a shot marked Exclude
  Shot is kept but left out of the summary. Older Caldwell files read as before.
- Built on GMP 1.1.77; About shows GMP engine 1.1.77. Results are unchanged.

## 13.35.0 (beta)

- More units to pick by clicking a value's unit, as in GMP 1.1.76: heat of explosion (Qex) in J/g as well as kJ/kg,
  grain density (Pc) and bulk density (Pcd) in g/cm³ and gr/in³ as well as kg/m³ and lb/ft³, and the bore
  cross-section (Aeff) in cm² as well as mm² and in². Only the display changes: loads still keep Qex in kJ/kg, Pc and
  Pcd in kg/m³ and Aeff in mm², as Gordon's Reloading Tool reads them. There is no J/gr, as it would mix metric and
  imperial units. Suggested by George (ZA).
- Built on GMP 1.1.76; About shows GMP engine 1.1.76. Results are unchanged.

## 13.34.1 (beta)

- The macOS zips have an `Unblock Ogive.command` script beside Ogive.app. Open Terminal, drag the script onto it and
  press Return: it clears the download block from that Ogive folder only (no password, no other macOS setting), so
  you no longer type the xattr command. READ ME.txt keeps the typed command as a fallback. Suggested by MarcoB.
- Built on GMP 1.1.73, as 13.34.0; results are unchanged.

## 13.34.0 (beta)

- Built on GMP 1.1.73; About shows GMP engine 1.1.73. Results are unchanged.

## 13.33.0 (beta)

- Ogive now runs on .NET 10 (was .NET 8, whose support ended in November 2026); the zips carry .NET 10.0.16, and
  results are unchanged: every load gives the same numbers, to the bit, as on .NET 8.
- On a Mac it needs macOS 12 (Monterey) or later, as before: .NET 10 asks for the same.
- Built on GMP 1.1.71; the ballistics engine is unchanged, so every result stays the same.

## 13.32.0 (beta)

- Labradar LX downrange columns with a decimal distance, such as V9.14, are kept on import again (only the muzzle
  speed was kept). LX files saved with tabs between the columns import too.
- Garmin Xero files with ";" between the columns and a thousands point, such as "2.835,8", now import.
- Bullet drag: Save keeps the boundary layer you picked too, and the sheet and Downrange use it.
- Shot group follows a units change while it is open (figures, shot list, rings and numbers typed but not yet used).
- Ladder: clicking a unit the ladder does not use (pressure, say) leaves the ranges you typed as they are; before,
  the other ladders' ranges started over.
- A target photo that can't be read says so on the Shot group sheet, instead of nothing happening.
- A units change updates each sheet once (two sheets were told twice).
- Security: the zips bundle .NET runtime 8.0.34, and Microsoft.Data.Sqlite is 10.0.16, both for published security
  fixes.
- A correction to the 13.31.0 and 13.31.1 entries: they spoke of track diagrams. Ogive does not show any: a Labradar
  LX folder's shot tracks are kept in the load, and GMP shows them.
- Built on GMP 1.1.70; the ballistics engine is unchanged, so every result stays the same.

## 13.31.3 (beta)

- A Labradar LX set to another language, such as French, writes its headings in that language; Import Labradar file
  and Import Labradar folder now read these files like the English ones, with the shot tracks beside them. Before,
  they found no measurements.
- Built on GMP 1.1.68; the ballistics engine is unchanged, so every result stays the same.

## 13.31.2 (beta)

- A Labradar LX series file saved with "sep=;" (a "Shot ID" table with V0 and V9.15m columns, as in a multiple-series
  export) now imports, in metres; before, it gave "No measurements found". The seriesNShots.csv files beside it are
  left out.
- Built on GMP 1.1.61; the ballistics engine is unchanged, so every result stays the same.

## 13.31.1 (beta)

- A Labradar LX series stays in metres as the file writes it (V0, V9.14 and so on), with the track diagram's distances
  in m; before, a series whose distances were whole yards (9.14 m = 10 yd) was shown in yards. Files imported before
  keep their yards; import them again for metres.
- Built on GMP 1.1.59; the ballistics engine is unchanged, so every result stays the same.

## 13.31.0 (beta)

- Import Labradar file and Import Labradar folder also read the Labradar LX's series files (Series9.csv and the like):
  one series per file with its shots, speeds, date and time, and the Shot1.csv, Shot2.csv… files beside it add the
  track diagrams.
- Garmin Xero files saved by the ShotView app in another language, such as German (decimal commas), now import.
- Built on GMP 1.1.57; the ballistics engine is unchanged, so every result stays the same.

## 13.30.1 (beta)

- Chart axis numbers of 100,000 and more (pressure in psi or kPa) are no longer cut off at the chart's left edge.
- Your entries fits a 960×540 window in every language: the two "listed" buttons keep to one line and show their whole
  text as a tooltip, and the filter buttons shorten a long heading and give it whole in their tooltip.
- A load tab's tooltip starts with the load's whole name, then the file.
- Bullet drag: the speed column takes the room its heading needs, and a twist row's speed wraps instead of running under
  the twist.

## 13.30.0 (beta)

- A charge too small or too high for the case gives no result, as in Gordon's Reloading Tool, and says why. Gordon's
  five notes show under a result in GMP's order (friction below zero, under 85 % burnt, compressed over 103 %, hardly
  fits at 115 % or more, shot shell experimental), and the fill note calls a load compressed from 103 %.
- Typed values outside Gordon's limits are refused with the allowed range (barrel up to 2000 mm, twist 0 or more, Ba 0.1
  to 15, k 1.0001 to 1.5, powder temperature −20 to 60 °C). Values already in a file are kept.
- Measured: merge charges of the same mass into one (one Undo puts them back), and a Shot chart drawn like GMP's chrono
  chart, for all charges or the chosen one, with average lines and their values.
- Shot groups: paste a target photo with Ctrl+V (⌘V on the Mac), or drop a picture file on the target.
- Built on GMP 1.1.34: besides the no-result check, the powder's zb search starts from 0 each time.

## 13.29.0 (beta)

- Downrange has a fourth drag choice, Shape: it flies the bullet's own MC DRAG curve from the sizes kept on the Bullet
  drag from shape sheet, instead of a G1 or G7 BC. The BC box is greyed out while Shape is chosen; the card and PDF say
  the drag came from the bullet's shape, and the shape-fit warnings carry over. If no sizes are kept for the bullet,
  Downrange says where to keep them. It is an estimate: a maker's or measured BC usually comes closer to the real flight.
- Auto, G1 and G7 results are unchanged.
- Built on GMP 1.1.30. The ballistics engine has not changed since 1.1.25.

## 13.28.0 (beta)

- Bullet drag from shape (Library ▸ Model, or the command palette): the drag curve and BC of the open load's bullet,
  worked out from its shape by McCoy's MC DRAG method. Diameter, length, weight and boattail come from the load; type
  the nose length, the meplat and, if it isn't a tangent ogive, the head shape (RT/R). The sheet shows a drawing to
  scale, Cd from Mach 0.5 to 4 against G1 and G7, a table of Cd, G1 BC and G7 BC, the twist for a stability factor of
  1.5, and a warning when the shape is outside what the method was fitted to. It is an estimate: a maker's or measured
  BC is usually better. "Keep these sizes" saves them in Ogive's own bullets file; the GMP Database is never changed.
- Built on GMP 1.1.30. The ballistics engine has not changed since 1.1.25.

## 13.27.0 (beta)

- Pressure charts are coloured by how close they come to the max pressure: clear up to ten times the initial pressure
  (or Pmax −30 % if that is lower), fading in to silver at Pmax −25 %, silver to −15 %, silver to orange by −10 %,
  orange to −5 %, orange to red at the limit, red above. Dashed lines at Pmax −25 %, −15 % and the limit, named outside
  the chart on the right; a dot on the peak. Replaces 13.26.0's grey zone on every pressure chart and the printed card.
- The charge slider shows the same colours at the charges that give those pressures: full up to the selected charge,
  dimmed after it, with marks at −25 %, −15 % and the limit.

## 13.26.0 (beta)

- Pressure charts shade Gordon's zone, Pmax −15 % to −25 %: every pressure chart with a max pressure (Canvas, sensitivity,
  powder search, Lessons, the ladder's pressure panel and the printed card) shades 75–85 % of the limit. The curve and
  the limit line are drawn over it; screen readers and the chart tables read the zone too.
- Powder search says what a target needs: a pressure, velocity, BT or BLT target counts only with both a min and a max,
  as in Gordon's Reloading Tool.
- Built on GMP 1.1.25: About shows GMP engine 1.1.25. A projectile without its own initial pressure sets 250 bar (80 bar
  for CIP types 4 and 7), as in Gordon's Reloading Tool; 18 powders fitted for Kolbe's model have a vivacity 0.01 lower
  or higher (model speeds move by 0.7 fps at most). Gordon's model is unchanged.

## 13.25.1 (beta)

- Built on GMP 1.1.21: Kolbe's model runs about 5 times faster; results change by less than 0.003 % in speed and
  0.01 % in pressure. About shows GMP engine 1.1.21. Gordon's model is unchanged.

## 13.25.0 (beta)

- Built on GMP 1.1.20: About shows GMP engine 1.1.20. The ballistics engine has not changed since 1.0.0, so results
  are the same.
- Auto Fit warns when a fit's pressures can't be trusted. A fit that matches your speeds by pushing the burn values a
  long way, or by making the predicted pressure fall while the predicted speed rises, is no longer called a "Good
  fit": Auto Fit says to be careful, which values moved and how far, and where the speed rose as the pressure fell.
  You can still use it. The table shows the predicted peak pressure under each predicted speed, before and after the
  fit, and a line gives the speed and pressure at the highest ticked charge.
- A caution beside the pressure badge when your measured speeds near the load's charge run more than 2 % above the
  prediction, with a link to Powder calibration. Ogive and GMP use the same rule for this.
- Fixes from an outside review:
  - Charge for a target, the Explorer's powder list and the Finder's CSV give the last 0.01 gr step at or under the
    pressure ceiling or target, never one just over it.
  - The percent of the limit is rounded so it never disagrees with the Within/Near/Over badge (one decimal from 99 to
    101 %).
  - Batch runs: --model overrides a saved load's own model; Model and Pressure limit columns; numbers to the screen's
    decimals; a formula with no number says so. The --vary headings read the units Ogive writes and common spellings
    (F, C, cc, ml, fps, grains).
  - `ogive --help` (or -h) prints the help and exits without a window.
  - Measured: Enter commits a string's charge. Box labels put the charge and weight first and cut long names.
  - The Canvas charge card's percent line wraps, and a compressed load is noted beside the load ratio.
  - The jump planner marks steps over the pressure limit.
  - Import shows each string's labelled average and remembers the last chronograph.
- The macOS install steps in the README say in bold not to press Return too early.
- New and changed words in all 27 languages.

## 13.24.1 (beta)

- Built on GMP 1.1.19: About shows GMP engine 1.1.19. The ballistics engine has not changed since 1.0.0, so results
  are the same.
- Safer spreadsheet import: Ogive counts what a .xlsx file really unpacks to, not only what the file says about
  itself, and refuses a damaged or doctored file.
- Grams of water show four decimals: a case volume clicked to g H2O keeps 3.5651 as typed (before, 3.57).

## 13.24.0 (beta)

- Click a unit to switch just that field. As in Gordon's Reloading Tool, the unit beside a value is a button: click it
  and only that field changes unit, for example the charge in grains while everything else stays metric. Your choices
  are kept; Imperial, Metric and the Units panel leave them alone, and the Units panel's "Reset field units" puts them
  back. Only the units shown change, never the numbers behind them. Charlie's suggestion, and what Hackstock | Stefan
  asked for on Discord.
- Powder density has its own row in the Units panel, so grains for the charge leave Pc and Pcd in kg/m³. The weight
  row is now "Charge and bullet weight".
- The Loads folder folds away. On Home, click its heading to hide or show the list; with more than 12 loads it starts
  closed, and Ogive remembers your choice.

## 13.23.0 (beta)

- A switch for each unit. Next to Imperial | Metric on the top bar, the Units button lets you pick each unit on its
  own, as in Gordon's Reloading Tool: length, charge and bullet weight, velocity, pressure, energy, temperature, case
  capacity, gun weight, recoil, and range and weather. Imperial and Metric still set them all at once. Only the units
  shown change, never the numbers behind them. Idea from Hackstock | Stefan on Discord.
- The tour ends on Home. A tour started with nothing open finishes on the "Welcome to Ogive" page, and the empty load
  it opened closes again (unless you changed it).

## 13.22.0 (beta)

- First public release, as a beta: Ogive on Windows, macOS and Linux, with every result computed by GMP's engine,
  unchanged. Please report what you find on the Discord (see the README).
- The Database folder that comes with Ogive is the one GMP 1.0.0 ships, with Charlie's latest fixes.

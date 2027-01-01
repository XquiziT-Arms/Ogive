# What's new in Ogive 13.32.0

- **Labradar LX downrange speeds.** An LX file's downrange columns with a decimal distance, such as V9.14, were left
  out on import, so only the muzzle speed was kept. The downrange speeds are kept again. LX files saved with tabs
  between the columns import too.
- **Garmin Xero files with ";" between the columns** and a thousands point, such as "2.835,8", now import.
- **Bullet drag keeps the boundary layer.** Save on the Bullet drag sheet kept the nose length, meplat and head shape,
  but not the boundary layer you picked. It is kept now, and the sheet and Downrange use it the next time.
- **Shot group follows a units change.** Switching units while the Shot group sheet is open now changes its figures,
  shot list, rings and the numbers you typed but have not used yet.
- **The Ladder keeps your ranges.** Clicking a unit the ladder does not use (pressure, say) now leaves the ranges you
  typed as they are; before, the other ladders' ranges started over. Only a change to a ladder's own unit converts
  its range.
- **A target photo that can't be read says so** on the Shot group sheet, instead of nothing happening.
- **A units change updates each sheet once.** Two sheets were told twice.
- **Security.** The zips bundle .NET runtime 8.0.34, and SQLite is updated (Microsoft.Data.Sqlite 10.0.16), both for
  published security fixes.
- **A correction to the 13.31.0 and 13.31.1 notes.** They spoke of track diagrams. Ogive does not show any: a Labradar
  LX folder's shot tracks are kept in the load, and GMP shows them.
- **Built on GMP 1.1.70.** About shows GMP engine 1.1.70. The ballistics engine has not changed since 1.1.34, so every
  result stays the same.

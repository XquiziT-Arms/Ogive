# What's new in Ogive 13.40.0

- **Built on GMP 1.1.88.** About shows GMP engine 1.1.88. The ballistics engine is unchanged, so every result stays
  the same.
- **ShotMarker import:** "Import chronograph readings…" on the Measured page now reads ShotMarker exports, the .csv
  shot log and the .tar backup, the way GMP 1.1.88 does. Each string with velocities becomes a measured charge, and each string also gets its own
  shot group tab with the target face and the shots as ShotMarker placed them. Sighters and shots left out on the
  device are not counted. Strings are all taken in, as in GMP's default; there is no dialog to pick strings. Each
  string's note on its target is sized for its text, so every line shows.
- **Shot groups:** the row of sheets scrolls, with a scroll bar that stays in sight, once there are more sheets than
  fit (an import of many strings adds a sheet each), and the sheet shown is scrolled into sight. The groups' row and
  the Measured page's row of sheets keep their scroll bars in sight too.
- **ShotMarker on Group statistics:** a new ShotMarker view opens an export (read only, nothing is saved to the
  load). For each string it draws each shot's velocity against where it hit up or down, with a least-squares line,
  its slope (in per 100 fps, or mm per m/s), r² and the number of shots. With fewer than 8 shots, or a weak fit
  (r² under 0.3), it says plainly that the string shows no clear link. A table lists each shot's velocity, vertical
  impact, yaw and pitch, with the mean and SD of yaw and pitch (from the .csv shot log; the .tar backup has none).
- Not in this version: GMP 1.1.86's renamed and calculated load fields, since Ogive's load pages have no such fields.

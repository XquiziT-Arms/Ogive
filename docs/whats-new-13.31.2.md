# What's new in Ogive 13.31.2

- **Labradar LX multiple-series files.** An LX series file saved with "sep=;" (a "Shot ID" table with V0 and V9.15m
  columns, as in a multiple-series export) gave "No measurements found". Import Labradar file and Import Labradar
  folder now read it like the other LX files, in metres, and the seriesNShots.csv files beside it are left out.
- **Built on GMP 1.1.61.** About shows GMP engine 1.1.61. The ballistics engine has not changed since 1.1.34, so every
  result stays the same.

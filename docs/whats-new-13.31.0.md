# What's new in Ogive 13.31.0

- **Labradar LX files.** Import Labradar file and Import Labradar folder now also read the Labradar LX's series
  files (Series9.csv and the like). Before, an LX file gave "No measurements found". Each file becomes one series with its
  shots, speeds, date and time, and the Shot1.csv, Shot2.csv… files beside it add the track diagrams.
- **Garmin Xero files in other languages.** Files saved by the ShotView app in another language, such as German
  (Tempo, Durchschnitt, decimal commas like "826,9"), now import; before, they gave no data.
- **Built on GMP 1.1.57.** About shows GMP engine 1.1.57. The ballistics engine has not changed since 1.1.34, so every
  result stays the same.

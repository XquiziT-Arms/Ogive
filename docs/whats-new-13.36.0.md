# What's new in Ogive 13.36.0

- **Caldwell app .csv import.** Import on the Measure page now reads the .csv the current Caldwell app exports (one
  header row naming the columns: String Name, Shot Number, Velocity (FPS), Velocity (MPS), Exclude Shot, …, as from a
  VelociRadar), also when the file is dropped on Ogive. One series per string, named as in the app, shots in shot
  order, velocities from the m/s column (else ft/s); a shot marked Exclude Shot is kept but left out of the summary.
  Older Caldwell files read as before.
- **Built on GMP 1.1.77.** About shows GMP engine 1.1.77. The ballistics engine is unchanged, so every result stays
  the same.

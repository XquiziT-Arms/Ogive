# What's new in Ogive 13.26.0

- **Pressure charts shade Gordon's zone, Pmax −15 % to −25 %.** Every pressure chart with a max pressure (Canvas
  pressure over time and along the barrel, sensitivity, powder search, Lessons, the ladder's pressure panel and the
  printed card) shades 75–85 % of the limit with a quiet wash and a short label. The curve and the limit line are drawn
  over it; a chart without a limit has no zone. Screen readers and the chart tables read the zone too.
- **Powder search says what a target needs.** A pressure, velocity, BT or BLT target counts only with both a min and a
  max, as in Gordon's Reloading Tool; the how-to line and the "Set at least one target" message now say so.
- **Built on GMP 1.1.25.** About shows GMP engine 1.1.25. Brings in GMP's fixes since 1.1.21: a load's own initial
  pressure is the one the calculation uses, and a projectile without one sets 250 bar (80 bar for CIP types 4 and 7),
  as in Gordon's Reloading Tool; 18 powders fitted for Kolbe's model have a vivacity 0.01 lower or higher, refitted
  for the 0.1 µs step (model speeds move by 0.7 fps at most). Gordon's model is unchanged.

# What's new in Ogive 13.25.0

- **Built on GMP 1.1.20.** About now shows GMP engine 1.1.20. The ballistics engine itself has not changed since
  1.0.0, so your results are the same.
- **Auto Fit warns when a fit's pressures can't be trusted.** A fit can match your chronograph speeds by pushing the
  powder's burn values a long way, or by making the predicted pressure go down while the predicted speed goes up.
  Such a fit is no longer called a "Good fit": Auto Fit says to be careful, which values moved and how far, and where
  the speed rose as the pressure fell. You can still use it; just don't lean on its pressures when you work up a load.
  The table now shows the predicted peak pressure under each predicted speed, before and after the fit, and a line
  under the verdict gives the speed and pressure at the highest ticked charge.
- **A caution when your rifle runs ahead of the model.** When your measured speeds near the load's charge average
  more than 2 % above Ogive's prediction, a line beside the pressure badge says so, with a link to Powder calibration.
  The real pressure is then likely higher than the one shown. Ogive and GMP use the same rule for this.
- **Charge for a target never passes the pressure.** Charge for a target, the Explorer's powder list and the Finder's
  CSV now give the last 0.01 gr step at or under the pressure ceiling or target, never one just over it.
- **The percent of the limit agrees with the badge.** It is rounded so it never says over 100 % beside "Within", or
  under it beside "Over"; from 99 to 101 % it shows one decimal.
- **Batch runs.** --model now overrides a saved load's own model, the table gains Model and Pressure limit columns,
  numbers use the screen's decimals, and a formula with no number says so. The --vary headings read the units Ogive
  writes ([gr H2O], [°F] and so on) and common spellings (F, C, cc, ml, fps, grains); the units are listed in --help.
- **ogive --help** (or -h) prints the help and exits without opening a window.
- **Smaller fixes.** In Measured, Enter commits a string's charge. Box labels put the charge and weight first and cut
  long names. The Canvas charge card's percent line wraps, and a compressed load is noted beside the load ratio. The
  jump planner marks steps over the pressure limit. Import shows each string's labelled average and remembers the last
  chronograph you picked.
- New and changed words in all 27 languages.

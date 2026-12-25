# What's new in Ogive 13.30.0

- **Gordon's checks (GMP 1.1.34).** A charge too small or too high for the case now gives no result, as in Gordon's
  Reloading Tool, and says why: "The charge is too small for this case" or too high, instead of a general note. The
  canvas, ladder, grid, Monte Carlo, workup and sweeps leave that charge blank.
  - Gordon's five notes under a result, in GMP's order: friction below zero, under 85 % burnt, compressed (over 103 %),
    hardly fits (115 % or more), and shot shell experimental.
  - The canvas's fill note and the powder synthesis report now call a load compressed from 103 %, GMP's line (it was
    100 %).
  - Typed values outside Gordon's limits are refused with the allowed range in the unit shown: barrel up to 2000 mm,
    twist 0 or more, Ba 0.1 to 15, k 1.0001 to 1.5, powder temperature −20 to 60 °C. A value already in a file is
    kept.
  - The typo check no longer offers a charge slip that would give no result.
- **Measured: merge charges.** Pick several charges of the same mass (Ctrl/⌘+click or Shift+click) and Merge charges
  moves their shots into the first one. One Undo puts them back. When the button is off, its tooltip says why.
- **Measured: shot chart.** The lower card has a third choice, Shot chart, drawn like GMP's chrono chart:
  - All charges: each charge's shots side by side and joined, with a line through the charge averages.
  - Chosen charge: its shots joined, velocity on the left and pressure on the right, each average as a line with its
    value in a box. A shot left out is drawn hollow.
  - The axes sit on round numbers and stay put from charge to charge.
- **Shot groups: paste or drop a target photo.** Ctrl+V (⌘V on the Mac) pastes a picture from the clipboard as the
  target photo, and a picture file dropped on the target does the same. Both go through the same checks as Load photo
  and undo in one step.
- **Built on GMP 1.1.34.** About shows GMP engine 1.1.34. Besides the no-result check above, the powder's zb search now
  starts from 0 each time, so a powder used again never keeps an older value.

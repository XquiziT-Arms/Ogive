# Ogive changelog

Newest first.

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

# What's new in Ogive 13.28.0

- **Bullet drag from shape** (Library ▸ Model, or the command palette): the drag curve and BC of the open load's bullet,
  worked out from its shape by McCoy's MC DRAG method (the US Army's 1974 report, written fresh from it). The bullet's
  diameter, length, weight and boattail come from the load; type the nose length and the meplat, and the head shape
  (RT/R: 1 for a tangent ogive, less for a secant one) if it isn't tangent. The sheet shows:
  - a drawing of the bullet to scale;
  - the drag coefficient from Mach 0.5 to 4, against G1 and G7 scaled to meet it at the load's muzzle speed;
  - a table of Cd, G1 BC and G7 BC at each Mach number;
  - the twist that gives a stability factor of 1.5 at several muzzle speeds (Miller's formula, standard air);
  - a warning when the nose or the boattail is outside the shapes the method was fitted to.
- It is an estimate from the shape (about 3 % above the speed of sound, 6 % below it and up to 11 % near it): a BC from
  the bullet's maker or measured over a chronograph is usually better. Drops stay on Downrange.
- **Keep these sizes** saves the nose, meplat and head shape with the bullet in Ogive's own bullets file (`shapes`), so
  the next time the sheet opens on that bullet they are filled in. The GMP Database is never changed.
- Asked for by BNP1.
- **Built on GMP 1.1.30.** About shows GMP engine 1.1.30. The ballistics engine itself has not changed since 1.1.25.

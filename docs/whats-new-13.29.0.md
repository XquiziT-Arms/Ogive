# What's new in Ogive 13.29.0

- **Downrange flies the bullet's shape curve**: Downrange's drag list has a fourth choice, **Shape**, next to Auto, G1
  and G7. It flies the drag curve worked out from the bullet's kept shape by McCoy's MC DRAG method, the same curve the
  Bullet drag from shape sheet draws, instead of a BC and a G1 or G7 table. The bullet's diameter, length, weight and
  boattail come from the load, the nose, meplat and head shape from the sizes kept on the sheet.
  - The BC box is greyed out while Shape is chosen, and a line under it says why. A typed BC is kept for G1 and G7.
  - The curve runs from Mach 0.5 to 4; below Mach 0.5 (and above 4) the drag is held at the end value.
  - The dope card and its PDF say "drag from the bullet's shape (MC DRAG)" where they would show the BC.
  - The vertical spread works with Shape too.
  - With no kept shape, Downrange says where to keep one (Library ▸ Model tools ▸ Bullet drag from shape, then Keep
    these sizes). A kept shape that doesn't fit the load's bullet says so too.
  - A shape outside the method's fit still flies, with the sheet's warning under the BC box.
- It is an estimate from the shape: a BC from the bullet's maker or measured over a chronograph is usually better.
  Shape is only used when you choose it; Auto, G1 and G7 give the same drops as before.
- The Bullet drag from shape sheet has a line saying Downrange can fly its curve.
- **Built on GMP 1.1.30.** About shows GMP engine 1.1.30. The ballistics engine itself has not changed since 1.1.25.

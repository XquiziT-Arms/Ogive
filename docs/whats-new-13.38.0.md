# What's new in Ogive 13.38.0

- **True the BC from your own shots.** The Downrange sheet has a new card, True the BC. Type speeds at two or more
  distances (a chronograph near the muzzle and a second one or a radar further out), or the drops you measured at
  ranges past the zero (in MOA, mil, inches or cm), and Ogive finds the BC that matches them in the air and wind of
  the sheet (a range day's too). With the bullet's shape chosen, it trues a factor on the shape's drag instead.
  One point is matched exactly; several are matched as closely as they can be, and each row shows what the model
  gives there.
- **Keep it, marked trued.** Keep it stores the value with the load's downrange settings, with the date and how it
  was found, and adds the drag choice Trued. The load's BC and the database are never changed; Auto, G1, G7 and Shape
  fly exactly as before, and Remove takes the trued value away again.
- **Drops take in other errors too.** A drop truing also absorbs any error in the muzzle velocity, the zero or the
  scope's clicks, so get the muzzle velocity right first (true it with speeds, or at a middle range).
- The engine is unchanged: every existing result stays the same.

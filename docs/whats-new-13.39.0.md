# What's new in Ogive 13.39.0

- **Rank a ladder's charges by how steady they shot.** Group statistics in ladder mode has a new card under the
  ladder, Load ranking. It puts each charge's mean radius, its spread up and down, and the up-and-down spread its
  velocity SD adds (worked out with the Downrange sheet's air, zero and BC for the load) as one length at a target
  distance, and adds them root-sum-square. The target is the Downrange sheet's farthest row unless you type one.
- **Ranges, not a single winner.** Every score has a 90 % range from your own shot counts. Charges whose ranges
  overlap the first one show as "Can't tell apart", and then no charge is named; more shots narrow the ranges. Small
  samples say so, with the shot counts beside each row.
- **Weights by hand, if you want them.** "Set weights by hand" scales each figure 0 to 1 across the charges and adds
  them with your weights, a flat stretch from the Flat spots sheet included. "Back to the distance-based score"
  returns to the default. The flat stretch is shown for information otherwise.
- It ranks only the loads you tested and gives no charge advice. The help page for Group statistics has the formula.
- The engine is unchanged: every existing result stays the same.

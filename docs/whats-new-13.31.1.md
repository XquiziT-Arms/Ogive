# What's new in Ogive 13.31.1

- **Labradar LX series in metres.** A Labradar LX series was shown in yards when its distances came out as whole
  yards (the LX's 9.14 m is 10 yd), though the file writes every distance in metres. An LX series now stays in metres as
  written: the columns are V0, V9.14 and so on, and the track diagram's distances are in m. Files imported before keep
  their yards; import them again for metres.
- **Built on GMP 1.1.59.** About shows GMP engine 1.1.59. The ballistics engine has not changed since 1.1.34, so every
  result stays the same.

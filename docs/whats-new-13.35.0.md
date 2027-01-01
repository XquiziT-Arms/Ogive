# What's new in Ogive 13.35.0

- **More units to pick by clicking a value's unit**, as in GMP 1.1.76. **Heat of explosion (Qex)** can show in J/g
  as well as kJ/kg (1 J/g is 1 kJ/kg, so the number stays the same). **Grain density (Pc)** and **Bulk density (Pcd)**
  can show in g/cm³ and gr/in³ as well as kg/m³ and lb/ft³ (1 g/cm³ = 1000 kg/m³; 1 gr/in³ ≈ 3.9543 kg/m³). The
  **bore cross-section (Aeff)** can show in cm² as well as mm² and in² (1 cm² = 100 mm²). Only the display changes:
  loads still keep Qex in kJ/kg, Pc and Pcd in kg/m³ and Aeff in mm², as Gordon's Reloading Tool reads them, and a
  value typed in g/cm³ or cm² is stored as exactly the number typed in kg/m³ or mm² would be. There is no J/gr, as it
  would mix metric and imperial units. Suggested by George (ZA).
- **Built on GMP 1.1.76.** About shows GMP engine 1.1.76. The ballistics engine is unchanged, so every result stays
  the same.

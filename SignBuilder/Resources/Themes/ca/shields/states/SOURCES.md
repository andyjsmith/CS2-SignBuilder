# Sources

The provincial and territorial route shields here come from OpenStreetMap Americana
(https://github.com/osm-americana/openstreetmap-americana, commit 5775d69), CC0 1.0 (public domain dedication).
Files named `*_wide.svg` are the artwork for three-character numbers.

- Artwork from Americana's `icons/` folder: the blank shield, with Americana's recoloring (`colorLighten`,
  `colorDarken`) and mirroring applied.
- Drawn shapes: drawn by Americana's shield generator (`@americana/maplibre-shield-generator` 0.2.1, CC0 1.0) with
  the shape and colors from Americana's `src/js/shield_defs.js`, recorded as SVG paths.

The number boxes (`num`, `top`, `dx` in `theme.json`) are derived from each shield's text padding in Americana.

| Network | Shield | Americana network | Source |
|---|---|---|---|
| `CA:AB` | Alberta | `CA:AB:primary` | drawn: pentagon |
| `CA:AB:secondary` | Alberta secondary | `CA:AB:secondary` | drawn: ellipse |
| `CA:BC` | British Columbia | `CA:BC` | `icons/` `shield_ca_bc_2.svg`, `shield_ca_bc_3.svg` |
| `CA:MB` | Manitoba | `CA:MB:PTH` | drawn: pentagon |
| `CA:MB:PR` | Manitoba provincial road | `CA:MB:PR` | drawn: ellipse |
| `CA:NB` | New Brunswick | `CA:NB:primary` | `icons/` `shield_ca_nb.svg` |
| `CA:NB:secondary` | New Brunswick collector | `CA:NB:secondary` | `icons/` `shield_ca_nb.svg` |
| `CA:NB:tertiary` | New Brunswick local | `CA:NB:tertiary` | `icons/` `shield_ca_nb.svg` |
| `CA:NL` | Newfoundland and Labrador | `CA:NL` | drawn: roundedRectangle |
| `CA:NS:H` | Nova Scotia 100-series | `CA:NS:H` | drawn: escutcheon |
| `CA:NS:T` | Nova Scotia trunk | `CA:NS:T` | `icons/` `shield_badge_2.svg`, `shield_badge_3.svg` |
| `CA:NS:R` | Nova Scotia route | `CA:NS:R` | drawn: roundedRectangle |
| `CA:NT` | Northwest Territories | `CA:NT` | `icons/` `shield_ca_nt.svg` |
| `CA:ON:secondary` | Ontario secondary | `CA:ON:secondary` | drawn: trapezoid |
| `CA:ON:tertiary` | Ontario tertiary | `CA:ON:tertiary` | drawn: roundedRectangle |
| `CA:PE` | Prince Edward Island | `CA:PE` | `icons/` `shield_ca_pe.svg` |
| `CA:QC:R` | Quebec route | `CA:QC:R` | `icons/` `shield_ca_qc_r.svg` |
| `CA:SK` | Saskatchewan | `CA:SK:primary` | drawn: pentagon |
| `CA:SK:secondary` | Saskatchewan secondary | `CA:SK:secondary` | `icons/` `shield_ca_sk_secondary.svg` |
| `CA:SK:tertiary` | Saskatchewan tertiary | `CA:SK:tertiary` | drawn: pentagon |
| `CA:YT` | Yukon | `CA:YT` | drawn: roundedRectangle |

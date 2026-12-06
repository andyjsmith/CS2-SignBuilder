# Sources

The state, District of Columbia and territorial route shields here come from OpenStreetMap Americana
(https://github.com/osm-americana/openstreetmap-americana, commit 5775d69), CC0 1.0 (public domain dedication).
Files named `*_wide.svg` are the artwork for three-character numbers.

- Artwork from Americana's `icons/` folder: the blank shield, with Americana's recoloring (`colorLighten`,
  `colorDarken`) and mirroring applied.
- Drawn shapes: drawn by Americana's shield generator (`@americana/maplibre-shield-generator` 0.2.1, CC0 1.0) with
  the shape and colors from Americana's `src/js/shield_defs.js`, recorded as SVG paths.

The number boxes (`num`, `top`, `dx` in `theme.json`) are derived from each shield's text padding in Americana.

Exceptions (rows with no Americana network): District of Columbia, Kansas, Tennessee and Utah are public-domain
drawings from Wikimedia Commons (https://commons.wikimedia.org/wiki/File:<name>), cleaned of editor metadata and
their sample numbers. Their number boxes are set by eye.

| Network | Shield | Americana network | Source |
|---|---|---|---|
| `US:AL` | Alabama | `US:AL` | `icons/` `shield_us_al_2.svg`, `shield_us_al_3.svg` |
| `US:AK` | Alaska | `US:AK` | `icons/` `shield_us_ak.svg` |
| `US:AZ` | Arizona | `US:AZ` | `icons/` `shield_us_az_2.svg`, `shield_us_az_3.svg` |
| `US:AR` | Arkansas | `US:AR` | `icons/` `shield_us_ar_2.svg`, `shield_us_ar_3.svg` |
| `US:CA` | California | `US:CA` | `icons/` `shield_us_ca_2.svg`, `shield_us_ca_3.svg` |
| `US:CO` | Colorado | `US:CO` | `icons/` `shield_us_co.svg` |
| `US:CT` | Connecticut | `US:CT` | drawn: roundedRectangle |
| `US:DE` | Delaware | `US:DE` | drawn: ellipse |
| `US:DC` | District of Columbia | — | Wikimedia Commons `DC-295.svg` (TwinsMetsFan; public domain, simple geometry), without its number |
| `US:FL` | Florida | `US:FL` | `icons/` `shield_us_fl_2.svg`, `shield_us_fl_3.svg` |
| `US:GA` | Georgia | `US:GA` | `icons/` `shield_us_ga_2.svg`, `shield_us_ga_3.svg` |
| `US:HI` | Hawaii | `US:HI` | `icons/` `shield_tri_convex_2.svg`, `shield_tri_convex_3.svg` |
| `US:ID` | Idaho | `US:ID` | `icons/` `shield_us_id_2.svg`, `shield_us_id_3.svg` |
| `US:IL` | Illinois | `US:IL` | drawn: roundedRectangle |
| `US:IN` | Indiana | `US:IN` | drawn: roundedRectangle |
| `US:IA` | Iowa | `US:IA` | drawn: pill |
| `US:KS` | Kansas | — | Wikimedia Commons `K-blank.svg` (Scott Nazelrod, Jonathan N. Winkler, after KDOT; released into the public domain); the wide plate stretches its sunflower 1.25× |
| `US:KY` | Kentucky | `US:KY` | drawn: pill |
| `US:LA` | Louisiana | `US:LA` | `icons/` `shield_us_la_2.svg`, `shield_us_la_3.svg` |
| `US:ME` | Maine | `US:ME` | drawn: roundedRectangle |
| `US:MD` | Maryland | `US:MD` | `icons/` `shield_us_md_2.svg`, `shield_us_md_3.svg` |
| `US:MA` | Massachusetts | `US:MA` | drawn: roundedRectangle |
| `US:MI` | Michigan | `US:MI` | drawn: diamond |
| `US:MN` | Minnesota | `US:MN` | `icons/` `shield_us_mn_2.svg`, `shield_us_mn_3.svg` |
| `US:MS` | Mississippi | `US:MS` | drawn: ellipse |
| `US:MO` | Missouri | `US:MO` | `icons/` `shield_us_mo_2.svg`, `shield_us_mo_3.svg` |
| `US:MT` | Montana | `US:MT` | drawn: roundedRectangle |
| `US:NE` | Nebraska | `US:NE` | drawn: trapezoid |
| `US:NV` | Nevada | `US:NV` | `icons/` `shield_us_nv.svg` |
| `US:NH` | New Hampshire | `US:NH` | `icons/` `shield_us_nh_2.svg`, `shield_us_nh_3.svg` |
| `US:NJ` | New Jersey | `US:NJ` | drawn: ellipse |
| `US:NM` | New Mexico | `US:NM` | `icons/` `shield40_us_nm_2.svg`, `shield40_us_nm_3.svg` |
| `US:NY` | New York | `US:NY` | `icons/` `shield_us_ny_2.svg`, `shield_us_ny_3.svg` |
| `US:NC` | North Carolina | `US:NC` | drawn: diamond |
| `US:ND` | North Dakota | `US:ND` | `icons/` `shield_us_nd_2.svg`, `shield_us_nd_3.svg` |
| `US:OH` | Ohio | `US:OH` | `icons/` `shield_us_oh_2.svg`, `shield_us_oh_3.svg` |
| `US:OK` | Oklahoma | `US:OK` | `icons/` `shield_us_ok_2.svg`, `shield_us_ok_3.svg`, the outline enlarged to fill the plate |
| `US:OR` | Oregon | `US:OR` | `icons/` `shield_us_or_2.svg`, `shield_us_or_3.svg` |
| `US:PA` | Pennsylvania | `US:PA` | `icons/` `shield_us_pa_2.svg`, `shield_us_pa_3.svg` |
| `US:RI` | Rhode Island | `US:RI` | drawn: roundedRectangle |
| `US:SC` | South Carolina | `US:SC` | `icons/` `shield_us_sc.svg` |
| `US:SD` | South Dakota | `US:SD` | `icons/` `shield_us_sd_2.svg`, `shield_us_sd_3.svg` |
| `US:TN` | Tennessee | — | Wikimedia Commons `Tennessee blank.svg` (Fredddie; public domain, Tennessee MUTCD supplement sign T-S-8) |
| `US:TN:secondary` | Tennessee secondary | `US:TN:secondary` | drawn: triangle |
| `US:TX` | Texas | `US:TX` | drawn: roundedRectangle |
| `US:UT` | Utah | — | Wikimedia Commons `Utah 68.svg` (template by Fredddie; public domain, Utah MUTCD supplement sign GS1-4a), without its number |
| `US:VT` | Vermont | `US:VT` | `icons/` `shield_us_vt_2.svg`, `shield_us_vt_3.svg` |
| `US:VA` | Virginia | `US:VA` | drawn: escutcheon |
| `US:WA` | Washington | `US:WA` | `icons/` `shield_us_wa.svg` |
| `US:WV` | West Virginia | `US:WV` | drawn: roundedRectangle |
| `US:WI` | Wisconsin | `US:WI` | `icons/` `shield_us_wi_2.svg`, `shield_us_wi_3.svg` |
| `US:WY` | Wyoming | `US:WY` | drawn: roundedRectangle |
| `US:AS` | American Samoa | `US:AS` | `icons/` `shield_us_as.svg` |
| `US:GU` | Guam | `US:GU` | `icons/` `shield_us_gu_2.svg`, `shield_us_gu_3.svg` |
| `US:MP` | Northern Mariana Islands | `US:MP` | `icons/` `shield_us_mp_2.svg`, `shield_us_mp_3.svg` |
| `US:PR` | Puerto Rico | `US:PR:primary` | drawn: escutcheon |
| `US:PR:secondary` | Puerto Rico secondary | `US:PR:secondary` | drawn: pentagon |
| `US:PR:tertiary` | Puerto Rico tertiary | `US:PR:tertiary` | drawn: ellipse |
| `US:VI` | U.S. Virgin Islands | `US:VI` | drawn: pill |
| `US:TX:FM` | Texas Farm to Market | `US:TX:FM` | `icons/` `shield_us_tx_outline.svg` |

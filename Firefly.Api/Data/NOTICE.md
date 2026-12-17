# Country boundaries

`countries.geojson.gz` derives from Natural Earth **v5.1.2**, Admin 0 Countries,
1:10 million, WGS84. Source and checksum are pinned in
`scripts/update-country-boundaries.py`; run it with Python 3 to reproduce the file.
Only geometry, ISO_A2_EH and English names are retained; coordinates are not simplified.
The compressed file is embedded in the API assembly; no runtime download is needed.

Natural Earth data is **public domain**:
https://www.naturalearthdata.com/about/terms-of-use/
https://www.naturalearthdata.com/downloads/10m-cultural-vectors/10m-admin-0-countries/

These are generalized cartographic, mostly de facto boundaries, not legal or cadastral
boundaries. Coastal points, small territories and disputed areas can be ambiguous.
Country lookup does not infer a nearby country when the point is outside the polygons.
Unassigned ISO codes are excluded. Explicit ISO groupings for Somaliland, Northern
Cyprus, the Cyprus buffer/base areas and Guantanamo are recorded in the rebuild script;
this is an application convention, not a sovereignty determination.

Geometry processing uses NetTopologySuite 2.6.0 (BSD-3-Clause):
https://github.com/NetTopologySuite/NetTopologySuite/blob/v2.6.0/License.md

"""Rebuild the embedded public-domain Natural Earth v5.1.2 country dataset."""
import gzip
import hashlib
import io
import json
from pathlib import Path
from urllib.request import urlopen

SOURCE = "https://raw.githubusercontent.com/nvkelso/natural-earth-vector/v5.1.2/geojson/ne_10m_admin_0_countries.geojson"
SHA256 = "239eec57ac17f100a11e2536cffc56752c318b50ae765b0918ff7aab4ce8f255"
ROOT = Path(__file__).resolve().parents[1]


def build(raw):
    if hashlib.sha256(raw).hexdigest() != SHA256:
        raise ValueError("Source checksum mismatch")
    features = []
    # ISO attribution for enclaves/de facto areas without an ISO_A2_EH value.
    overrides = {
        "Somaliland": ("SO", "Somalia"),
        "Northern Cyprus": ("CY", "Cyprus"),
        "Cyprus No Mans Area": ("CY", "Cyprus"),
        "Akrotiri Sovereign Base Area": ("CY", "Cyprus"),
        "Dhekelia Sovereign Base Area": ("CY", "Cyprus"),
        "US Naval Base Guantanamo Bay": ("CU", "Cuba"),
    }
    for feature in json.loads(raw)["features"]:
        props = feature["properties"]
        code, name = overrides.get(props["ADMIN"], (props["ISO_A2_EH"], props["NAME_EN"]))
        if len(code) != 2 or not code.isalpha():
            continue  # Unassigned/disputed areas have no invented ISO code.
        features.append({"type": "Feature", "properties": {"code": code, "name": name},
                         "geometry": feature["geometry"]})
    content = json.dumps({"type": "FeatureCollection", "features": features},
                         separators=(",", ":"), ensure_ascii=False).encode()
    target = ROOT / "Firefly.Api/Data/countries.geojson.gz"
    target.parent.mkdir(parents=True, exist_ok=True)
    output = io.BytesIO()
    with gzip.GzipFile(fileobj=output, mode="wb", mtime=0, filename="") as stream:
        stream.write(content)
    target.write_bytes(output.getvalue())
    print(f"Wrote {len(features)} country features, {target.stat().st_size} bytes")


if __name__ == "__main__":
    with urlopen(SOURCE, timeout=60) as response:
        build(response.read())

# Packs Natural Earth 1:50m GeoJSON (countries, lakes, populated places; public domain) into src/ByteOracle.Graph/Assets/world.bin.gz.
# Usage: python3 tools/convert-world-map.py <folder with countries50.geojson, lakes50.geojson, places.geojson> <output>
# Source: https://github.com/nvkelso/natural-earth-vector (v5.1.2, geojson/ne_50m_*)
import json, struct, gzip, sys
src, out = sys.argv[1], sys.argv[2]
def rings(geom):
    t = geom["type"]
    polys = geom["coordinates"] if t == "MultiPolygon" else [geom["coordinates"]]
    for poly in polys:
        for ring in poly:
            yield ring
def q(v, scale=100): return int(round(v*scale))
buf = bytearray(b"BOWM")
buf += struct.pack("<H", 1)
sections = []
countries = json.load(open(f"{src}/countries50.geojson", encoding="utf-8"))
land = []
labels = []
for f in countries["features"]:
    for ring in rings(f["geometry"]):
        pts = []
        last = None
        for lon, lat in ring:
            p = (q(lon), q(lat))
            if p != last: pts.append(p); last = p
        if len(pts) >= 3: land.append(pts)
    pr = f["properties"]
    labels.append((pr.get("NAME") or pr.get("ADMIN"), pr.get("LABEL_X"), pr.get("LABEL_Y"), int(pr.get("LABELRANK") or 9)))
lakes = []
for f in json.load(open(f"{src}/lakes50.geojson", encoding="utf-8"))["features"]:
    for ring in rings(f["geometry"]):
        pts = [(q(lon), q(lat)) for lon, lat in ring]
        if len(pts) >= 3: lakes.append(pts)
places = []
for f in json.load(open(f"{src}/places.geojson", encoding="utf-8"))["features"]:
    pr = f["properties"]
    lon, lat = f["geometry"]["coordinates"]
    places.append((pr["name"], lon, lat, int(pr.get("scalerank") or 10)))
def write_rings(rs):
    global buf
    buf += struct.pack("<I", len(rs))
    for pts in rs:
        buf += struct.pack("<I", len(pts))
        for x, y in pts: buf += struct.pack("<hh", x, y)
def write_labels(ls):
    global buf
    ls = [l for l in ls if l[0] and l[1] is not None]
    buf += struct.pack("<I", len(ls))
    for name, lon, lat, rank in ls:
        b = name.encode("utf-8")
        buf += struct.pack("<B", len(b)) + b + struct.pack("<hhB", q(lon), q(lat), min(rank, 255))
write_rings(land); write_rings(lakes); write_labels(labels); write_labels(places)
open(out, "wb").write(gzip.compress(bytes(buf), 9))
print(len(land), "land rings", len(lakes), "lakes", len(labels), "countries", len(places), "places", len(buf), "raw bytes")

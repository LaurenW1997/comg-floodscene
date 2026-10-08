#!/usr/bin/env python3
"""One-off migration (October 2026) of the deposited files from the three-file layout
(Exp*_sfcheadsubrt_4pts.csv at 6 decimals, ida_sites_all.json, metadata.json) to the
two-file layout of export_products.py (Exp*_hydrographs.csv at 0.1 mm and
<location_id>_forcing.json carrying the node metadata). Values are unchanged apart from
the rounding; a re-export on the model server reproduces them (verify_products.py)."""
import json, os, sys
import pandas as pd
sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
from floodscene_config import load_config, hydrograph_name, forcing_name, scene_xz

root = os.path.join(os.path.dirname(__file__), "..", "..")
cfg = load_config(os.path.join(root, "config", "new_orleans_french_quarter.json"))
hyd, frc = os.path.join(root, "data", "hydrographs"), os.path.join(root, "data", "forcing")
meta = json.load(open(os.path.join(hyd, "metadata.json")))
src = sys.argv[1] if len(sys.argv) > 1 else os.path.join(frc, "ida_sites_all.json")
old = json.load(open(src))
dec = cfg["export"]["depth_decimals"]
for exp in cfg["experiments"]:
    df = pd.read_csv(os.path.join(hyd, exp["name"] + "_sfcheadsubrt_4pts.csv"), index_col=0)
    df.round(dec).to_csv(os.path.join(hyd, hydrograph_name(cfg, exp["name"])), float_format="%%.%df" % dec)
df = pd.read_csv(os.path.join(hyd, "Exp1_full_record_4pts.csv"), index_col=0)
df.round(dec).to_csv(os.path.join(hyd, hydrograph_name(cfg, "Exp1_full_record")), float_format="%%.%df" % dec)
site = [x for x in old["sites"] if x["id"] == cfg["location_id"]][0]   # the old file held several sites; never take sites[0]
nodes = []
for n in meta["nodes"]:
    x, z = scene_xz(cfg, n["lat"], n["lon"])
    nodes.append({"y": n["y"], "x": n["x"], "lat": n["lat"], "lon": n["lon"], "terrain_m": n["land_elevation_m"],
                  "scene_x": round(x, 3), "scene_z": round(z, 3)})
t0, t1 = old["metadata"]["time_window"]["start_utc"], old["metadata"]["time_window"]["end_utc"]
forcing = {
    "schema": "floodscene-export-1", "location_id": cfg["location_id"], "description": cfg["description"],
    "target": {"lat": cfg["target"]["lat"], "lon": cfg["target"]["lon"]},
    "quantity": cfg["model"]["land_quantity"], "depth_unit": "mm", "depth_decimals": dec,
    "vertical_datum": cfg["model"]["vertical_datum"],
    "aoi": {"rows": 2, "cols": 2, "node_order": "row-major, rows from south to north, columns from west to east; same order as the hydrograph columns"},
    "nodes": nodes,
    "window": {"start_utc": t0, "end_utc": t1, "step_hours": 1, "steps": len(old["time_utc"])},
    "time_convention": "each row pairs the water level at the labelled hour with the forcing value whose time stamp in the HRRR file lies nearest to that hour",
    "forcing_source": "HRRR, 3 km, hourly; " + old["metadata"].get("forcing_sampling", "nearest HRRR cell to the target"),
    "time_utc": old["time_utc"], "rain_mm_h": site["rain_mm_h"], "wind_speed_mps": site["wind_speed_mps"], "wind_dir_deg": site["wind_dir_deg"],
    "provenance": {"config": "config/new_orleans_french_quarter.json", "grid": meta["grid"],
                   "rain_file": old["metadata"].get("rain_file", cfg["forcing"]["rain_file"]), "wind_file": old["metadata"].get("wind_file", cfg["forcing"]["wind_file"]),
                   "runs": [{"name": k, "run_dir": v} for k, v in meta["runs"].items()],
                   "migrated_from": "ida_sites_all.json (site new_orleans_french_quarter) + metadata.json, 2026-10-08"},
}
with open(os.path.join(frc, forcing_name(cfg)), "w") as f:
    json.dump(forcing, f, separators=(",", ":"))
print("migrated")

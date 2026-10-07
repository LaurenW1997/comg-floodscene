#!/usr/bin/env python3
"""Node selection script (Section 3.3 and the first step of Section 3.4).

Reads the configuration file, finds the grid node nearest to the target coordinates,
and chooses the rows x cols block of nodes whose centroid lies nearest to the target
among the blocks that contain that node. Choosing a block of fixed size, rather than
every node within a distance, makes the number of nodes independent of where the
target falls relative to the grid. Every node in the block must be a land cell.

Usage (on the model server):
    python select_nodes.py --config ../config/new_orleans_french_quarter.json --out aoi_nodes.json

Nodes are listed row-major, rows from south to north and columns from west to east,
which is also the column order of the exported hydrograph files.
"""
import argparse, json, math, sys
import numpy as np
from floodscene_config import load_config, enu


def as_yx(arr, ny, nx):
    arr = np.squeeze(np.asarray(arr))
    if arr.shape == (ny, nx):
        return arr
    if arr.T.shape == (ny, nx):
        return arr.T
    raise SystemExit("grid array shape %s matches neither (%d,%d) nor its transpose" % (arr.shape, ny, nx))


def load_grid(cfg, path):
    import xarray as xr
    m = cfg["model"]
    ny, nx = int(m["grid_rows"]), int(m["grid_cols"])
    with xr.open_dataset(path) as g:
        lat = as_yx(g[m["lat_var"]].values, ny, nx); lon = as_yx(g[m["lon_var"]].values, ny, nx)
        mask = as_yx(g[m["mask_var"]].values, ny, nx); h = as_yx(g[m["depth_var"]].values, ny, nx)
    return lat, lon, mask, h


def nearest_node(lat, lon, lat0, lon0):
    d = (lat - lat0) ** 2 + (np.cos(np.radians(lat0)) * (lon - lon0)) ** 2
    y, x = np.unravel_index(int(np.argmin(d)), d.shape)
    return int(y), int(x)


def choose_block(lat, lon, lat0, lon0, yn, xn, rows, cols):
    """Among the rows x cols blocks that contain node (yn, xn), the one whose centroid is nearest the target."""
    best = None
    for y0 in range(yn - rows + 1, yn + 1):
        for x0 in range(xn - cols + 1, xn + 1):
            if y0 < 0 or x0 < 0 or y0 + rows > lat.shape[0] or x0 + cols > lat.shape[1]:
                continue
            blk_lat = float(lat[y0:y0 + rows, x0:x0 + cols].mean())
            blk_lon = float(lon[y0:y0 + rows, x0:x0 + cols].mean())
            e, n = enu(blk_lat, blk_lon, lat0, lon0)
            d = math.hypot(e, n)
            if best is None or d < best[0]:
                best = (d, y0, x0, blk_lat, blk_lon)
    return best


def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--config", required=True, help="FloodScene configuration file")
    p.add_argument("--grid", default=None, help="override model.grid_file of the configuration")
    p.add_argument("--out", default="aoi_nodes.json")
    a = p.parse_args(argv)

    cfg = load_config(a.config)
    grid_path = a.grid or cfg["model"]["grid_file"]
    lat0, lon0 = float(cfg["target"]["lat"]), float(cfg["target"]["lon"])
    rows, cols = int(cfg["aoi"]["rows"]), int(cfg["aoi"]["cols"])
    lat, lon, mask, h = load_grid(cfg, grid_path)
    yn, xn = nearest_node(lat, lon, lat0, lon0)
    d, y0, x0, clat, clon = choose_block(lat, lon, lat0, lon0, yn, xn, rows, cols)
    print("target %.6f N %.6f E; nearest node y=%d x=%d; %dx%d block y %d..%d x %d..%d, centroid %.6f %.6f, %.1f m from the target"
          % (lat0, lon0, yn, xn, rows, cols, y0, y0 + rows - 1, x0, x0 + cols - 1, clat, clon, d))
    land_value = int(cfg["model"].get("land_mask_value", 0))
    nodes, bad = [], []
    for y in range(y0, y0 + rows):
        for x in range(x0, x0 + cols):
            n = {"y": y, "x": x, "lat": float(lat[y, x]), "lon": float(lon[y, x]),
                 "mask": int(mask[y, x]), "terrain_m": -float(h[y, x])}
            nodes.append(n)
            if n["mask"] != land_value:
                bad.append((y, x, n["mask"]))
            print("  (y=%d, x=%d)  lat=%.6f lon=%.6f  mask=%d  terrain %+.3f m" % (y, x, n["lat"], n["lon"], n["mask"], n["terrain_m"]))
    if bad:
        sys.exit("block straddles the land-sea mask at %s; the water level there is an elevation, not a depth. Move the target or shrink the block." % bad)
    out = {"schema": "floodscene-nodes-1", "config": cfg["_path"], "grid": grid_path,
           "target": {"lat": lat0, "lon": lon0}, "nearest": {"y": yn, "x": xn},
           "aoi": {"rows": rows, "cols": cols, "y0": y0, "x0": x0, "centroid_lat": clat, "centroid_lon": clon,
                   "centroid_distance_m": d},
           "nodes": nodes}
    with open(a.out, "w") as f:
        json.dump(out, f, indent=2)
    print("wrote", a.out)


if __name__ == "__main__":
    main()

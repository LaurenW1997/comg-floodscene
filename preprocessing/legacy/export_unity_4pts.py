# -*- coding: utf-8 -*-
"""
Export the four anchor-node hydrographs that the Unity scene reads, for the four forcing runs.

Replaces print_bourbon_2x2.py for the CSV part. Differences that matter:
  * reads the SAME *_zeta_combined.nc files as extract_four_runs.py, so the headset shows
    exactly the nodes and values that Tables 3/5 and Figure 8 are computed from;
  * the nodes are fixed, not searched (see NODES); the script asserts they are land cells;
  * the window is the 96 h render window of Section 2.3.

Output (in OUT_DIR): Exp1..Exp4_sfcheadsubrt_4pts.csv, same header layout as before
("time,y{y}_x{x},..."), values in mm, so CSVParser.cs needs no change. Drop the four files
into  Ida_URP/Assets/Flood Data/  over the old ones.

RUN ON comsrv6:   python export_unity_4pts.py
"""
import os, glob, json
import numpy as np
import pandas as pd
import xarray as xr

# ==================================================================== CONFIG
BASE = "/home/ywan245/result_analysis/nonlinear"
RUNS = {  # Unity file prefix -> run directory (same directories as extract_four_runs.py)
    "Exp1": os.path.join(BASE, "0302_HOT_Mississippi_combine_USACE_Verified_Manning_0.028"),  # R1 full
    "Exp2": os.path.join(BASE, "Exp2_nowind"),     # R2 wind removed
    "Exp3": os.path.join(BASE, "Exp3_norain"),     # R3 precipitation removed
    "Exp4": os.path.join(BASE, "Exp4_riveronly"),  # R4 baseline
}
GRID_FILE = "/home/ywan245/result_analysis/grid/levee-ed/100m_MS_USACE_Verified.nc"

# The four anchor nodes (y, x), in the order the CSV columns are written.
# These are the nodes of aoi_topography.csv / Table 5 (corner (1345,3891) + 2x2).
NODES = [(1345, 3891), (1345, 3892), (1346, 3891), (1346, 3892)]

# Render window, Section 2.3 (inclusive -> 97 hourly rows)
T0, T1 = pd.Timestamp("2021-08-29 00:00"), pd.Timestamp("2021-09-02 00:00")

OUT_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "unity_4pts")
# ==================================================================== CONFIG


def as_yx(arr, ny, nx):
    arr = np.squeeze(np.asarray(arr))
    if arr.shape == (ny, nx):
        return arr
    if arr.T.shape == (ny, nx):
        return arr.T
    raise SystemExit("grid array shape %s matches neither (%d,%d) nor its transpose" % (arr.shape, ny, nx))


def read_node_values(path):
    """One hourly file -> values at NODES, oriented (y, x)."""
    with xr.open_dataset(path, engine="netcdf4") as ds:
        a = np.squeeze(ds["zeta_combined"].values)
    if a.shape != (NY, NX):
        if a.T.shape == (NY, NX):
            a = a.T
        else:
            raise SystemExit("%s: zeta_combined shape %s, expected (%d,%d)" % (path, a.shape, NY, NX))
    return [float(a[y, x]) for (y, x) in NODES]


os.makedirs(OUT_DIR, exist_ok=True)

# ---- grid: the nodes must all be WRF-Hydro land cells (zeta_combined = ponded depth in m there)
grid = xr.open_dataset(GRID_FILE)
NY, NX = 2680, 5510
mask = as_yx(grid["mask_rho"].values, NY, NX)
h = as_yx(grid["h"].values, NY, NX)
lat = as_yx(grid["lat_rho"].values, NY, NX)
lon = as_yx(grid["lon_rho"].values, NY, NX)
print("nodes:")
for (y, x) in NODES:
    print("  (y=%d, x=%d)  lon=%.6f lat=%.6f  mask=%d  land elev=%+.2f m"
          % (y, x, lon[y, x], lat[y, x], int(mask[y, x]), -float(h[y, x])))
    assert int(mask[y, x]) == 0, "node (%d,%d) is a ROMS ocean cell; zeta_combined there is an elevation, not a depth" % (y, x)

cols = ["y%d_x%d" % (y, x) for (y, x) in NODES]
summary = {}
for prefix, d in RUNS.items():
    files = sorted(glob.glob(os.path.join(d, "*_zeta_combined.nc")))
    if not files:
        raise FileNotFoundError("no *_zeta_combined.nc in " + d)
    rows = []
    for f in files:
        t = pd.to_datetime(os.path.basename(f).split("_")[0], format="%Y%m%d%H%M")
        if T0 <= t <= T1:
            rows.append([t] + read_node_values(f))
    df = pd.DataFrame(rows, columns=["time"] + cols).set_index("time").sort_index()
    n_expected = int((T1 - T0) / pd.Timedelta(hours=1)) + 1
    assert len(df) == n_expected, "%s: %d hourly files in window, expected %d" % (prefix, len(df), n_expected)
    assert (df.index[1:] - df.index[:-1] == pd.Timedelta(hours=1)).all(), prefix + ": gap in hourly files"

    df_mm = (df * 1000.0).clip(lower=0.0)  # m -> mm, dry-cell noise clamped to zero
    out = os.path.join(OUT_DIR, "%s_sfcheadsubrt_4pts.csv" % prefix)
    df_mm.to_csv(out, float_format="%.6f", date_format="%Y-%m-%dT%H:%M")
    mean = df_mm.mean(axis=1)
    summary[prefix] = {"rows": int(len(df_mm)), "mean_depth_mm_start": round(float(mean.iloc[0]), 1),
                       "mean_depth_mm_end": round(float(mean.iloc[-1]), 1),
                       "node_max_mm": [round(float(v), 1) for v in df_mm.max()]}
    print("%s  %d rows  mean depth %.1f -> %.1f mm  node max %s  -> %s"
          % (prefix, len(df_mm), mean.iloc[0], mean.iloc[-1], summary[prefix]["node_max_mm"], out))

with open(os.path.join(OUT_DIR, "metadata.json"), "w") as f:
    json.dump({"source": "zeta_combined (WRF-Hydro ponded depth at land cells), x1000 -> mm",
               "grid": GRID_FILE, "runs": RUNS,
               "nodes": [{"y": y, "x": x, "lon": float(lon[y, x]), "lat": float(lat[y, x]),
                          "land_elevation_m": -float(h[y, x])} for (y, x) in NODES],
               "window_utc": [str(T0), str(T1)], "summary": summary}, f, indent=2)
print("done ->", OUT_DIR)

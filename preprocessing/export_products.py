#!/usr/bin/env python3
"""Export script (Section 3.4, steps 2 to 4).

Reads the configuration file and the nodes chosen by select_nodes.py, cuts the hourly
model output of every experiment to the export window, and writes the two kinds of file
that the headset application reads:

  <out>/<Exp>_hydrographs.csv          ponded depth at every node of the block, one row per
                                       hour and one column per node, in mm (per scenario)
  <out>/<location_id>_forcing.json     hourly wind speed, wind direction (toward which the wind
                                       blows) and rainfall rate at the target, together with the
                                       node indices, coordinates and terrain elevations and the
                                       declaration of the quantity and datum (per location/event)

The wind components are reduced to a speed, (u^2 + v^2)^1/2, and a direction, atan2(u, v).
Forcing values are taken from the HRRR files that forced the coupled model, at the cell
nearest to the target coordinates (or at the nearest node, when the files are already on the
model grid). File names and paths come from the configuration; an <out>/export_log.json
records what was read.

Usage (on the model server):
    python export_products.py --config ../config/new_orleans_french_quarter.json \
        --nodes aoi_nodes.json --out exported
"""
import argparse, glob, json, math, os, re, warnings
from datetime import datetime, timezone
import numpy as np
import pandas as pd
from floodscene_config import load_config, hydrograph_name, forcing_name, scene_xz

warnings.filterwarnings("ignore", category=UserWarning)
MJD0 = datetime(1858, 11, 17, tzinfo=timezone.utc)


def as_yx(arr, ny, nx):
    arr = np.squeeze(np.asarray(arr))
    if arr.shape == (ny, nx):
        return arr
    if arr.T.shape == (ny, nx):
        return arr.T
    raise SystemExit("array shape %s matches neither (%d,%d) nor its transpose" % (arr.shape, ny, nx))


def wind_speed_dir(u, v):
    """Scalar speed and the direction the wind blows toward, degrees clockwise from north."""
    return math.sqrt(u * u + v * v), (math.degrees(math.atan2(u, v)) + 360.0) % 360.0


def hourly_files(run_dir, suffix, t0, t1):
    out = []
    pat = re.compile(r"(\d{12})" + re.escape(suffix) + "$")
    for f in sorted(glob.glob(os.path.join(run_dir, "*" + suffix))):
        m = pat.match(os.path.basename(f))
        if not m:
            continue
        t = pd.Timestamp(datetime.strptime(m.group(1), "%Y%m%d%H%M"))
        if t0 <= t <= t1:
            out.append((t, f))
    return out


def nearest_ij(lat, lon, lat0, lon0):
    d = (lat - lat0) ** 2 + (np.cos(np.radians(lat0)) * (lon - lon0)) ** 2
    j, i = np.unravel_index(int(np.argmin(d)), d.shape)
    return int(j), int(i)


def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--config", required=True)
    p.add_argument("--nodes", required=True, help="aoi_nodes.json from select_nodes.py")
    p.add_argument("--out", default="exported")
    p.add_argument("--start", default=None, help="override window.start_utc (e.g. for the full record)")
    p.add_argument("--end", default=None, help="override window.end_utc")
    p.add_argument("--suffix", default=None, help="append to the hydrograph file names, e.g. _full_record")
    a = p.parse_args(argv)
    import xarray as xr

    cfg = load_config(a.config)
    m, fc, win = cfg["model"], cfg["forcing"], cfg["window"]
    ny, nx = int(m["grid_rows"]), int(m["grid_cols"])
    sel = json.load(open(a.nodes))
    nodes = sel["nodes"]                                  # row-major, south to north, west to east
    land_value = int(m.get("land_mask_value", 0))
    for n in nodes:
        if n["mask"] != land_value:
            raise SystemExit("node (%d,%d) is not a land cell; the water level there is an elevation, not a depth" % (n["y"], n["x"]))
    rows, cols = int(sel["aoi"]["rows"]), int(sel["aoi"]["cols"])
    if rows * cols != len(nodes):
        raise SystemExit("%d nodes listed for a %dx%d block" % (len(nodes), rows, cols))
    t0 = pd.Timestamp(a.start or win["start_utc"]); t1 = pd.Timestamp(a.end or win["end_utc"])
    step = int(win.get("step_hours", 1))
    n_expected = int((t1 - t0) / pd.Timedelta(hours=step)) + 1
    unit_to_mm = 1000.0 if m["water_level_unit"] == "m" else 1.0
    decimals = int(cfg["export"]["depth_decimals"])
    os.makedirs(a.out, exist_ok=True)
    cols_csv = ["y%d_x%d" % (n["y"], n["x"]) for n in nodes]
    print("block %dx%d, CSV columns:" % (rows, cols), cols_csv)

    # ---- step 2: nodal hydrographs, one CSV per experiment
    log = {"experiments": {}}
    first_fields = {}
    for exp in cfg["experiments"]:
        files = hourly_files(exp["run_dir"], m["hourly_file_suffix"], t0, t1)
        if len(files) != n_expected:
            raise SystemExit("%s: %d hourly files in window, expected %d" % (exp["name"], len(files), n_expected))
        rows_out = []
        for t, f in files:
            with xr.open_dataset(f, engine="netcdf4") as ds:
                fld = as_yx(ds[m["water_level_var"]].values, ny, nx)
            rows_out.append([t] + [float(fld[n["y"], n["x"]]) for n in nodes])
            if exp is cfg["experiments"][0]:
                first_fields[t] = fld
        df = pd.DataFrame(rows_out, columns=["time"] + cols_csv).set_index("time").sort_index()
        assert (df.index[1:] - df.index[:-1] == pd.Timedelta(hours=step)).all(), exp["name"] + ": gap in hourly files"
        df_mm = (df * unit_to_mm).clip(lower=0.0).round(decimals)    # dry-cell noise clamped to zero
        name = hydrograph_name(cfg, exp["name"] + (a.suffix or ""))
        out = os.path.join(a.out, name)
        df_mm.to_csv(out, float_format="%%.%df" % decimals, date_format="%Y-%m-%dT%H:%M")
        mean = df_mm.mean(axis=1)
        log["experiments"][exp["name"]] = {"run_dir": exp["run_dir"], "file": name, "rows": int(len(df_mm)),
                                           "mean_depth_mm_start": round(float(mean.iloc[0]), 1),
                                           "mean_depth_mm_end": round(float(mean.iloc[-1]), 1),
                                           "node_max_mm": [round(float(v), decimals) for v in df_mm.max()]}
        print("%s  %d rows  mean depth %.1f -> %.1f mm  -> %s" % (exp["name"], len(df_mm), mean.iloc[0], mean.iloc[-1], out))

    # ---- steps 3 and 4: forcing series at the target and the JSON
    lat0, lon0 = float(cfg["target"]["lat"]), float(cfg["target"]["lon"])
    rain_ds = xr.open_dataset(fc["rain_file"], decode_times=False)
    wind_ds = xr.open_dataset(fc["wind_file"], decode_times=False)
    rv, rtv, uv, vv, wtv = fc["rain_var"], fc["rain_time_var"], fc["u_var"], fc["v_var"], fc["wind_time_var"]
    yn, xn = sel["nearest"]["y"], sel["nearest"]["x"]
    if fc.get("on_model_grid", False):
        jr = jw = yn; ir = iw = xn
        sampling = "model grid, nearest node to the target (y=%d, x=%d)" % (yn, xn)
    else:
        jr, ir = nearest_ij(rain_ds["lat"].values, rain_ds["lon"].values, lat0, lon0)
        jw, iw = nearest_ij(wind_ds["lat"].values, wind_ds["lon"].values, lat0, lon0)
        sampling = "nearest HRRR cell to the target: rain (j=%d, i=%d), wind (j=%d, i=%d)" % (jr, ir, jw, iw)
    print("forcing sampling:", sampling)
    rain_time, wind_time = rain_ds[rtv].values, wind_ds[wtv].values
    mjd0, mjd1 = ((pd.Timestamp(x).to_pydatetime().replace(tzinfo=timezone.utc) - MJD0).total_seconds() / 86400.0 for x in (t0, t1))
    for nm, tv in (("rain", rain_time), ("wind", wind_time)):
        if tv.min() > mjd0 + 1 / 48 or tv.max() < mjd1 - 1 / 48:
            raise SystemExit("%s file covers MJD %.3f..%.3f but the window needs %.3f..%.3f" % (nm, tv.min(), tv.max(), mjd0, mjd1))
    rain_to_mm_h = 3600.0 if fc.get("rain_unit", "kg m-2 s-1") == "kg m-2 s-1" else 1.0
    times, rain_mm_h, wspd, wdir = [], [], [], []
    for t in sorted(first_fields):
        dt = t.to_pydatetime().replace(tzinfo=timezone.utc)
        mjd = (dt - MJD0).total_seconds() / 86400.0
        ti_r = int(np.argmin(np.abs(rain_time - mjd))); ti_w = int(np.argmin(np.abs(wind_time - mjd)))
        rain = float(rain_ds[rv][ti_r, jr, ir].values)
        u = float(wind_ds[uv][ti_w, jw, iw].values); v = float(wind_ds[vv][ti_w, jw, iw].values)
        spd, ddir = wind_speed_dir(u, v)
        times.append(int(dt.timestamp())); rain_mm_h.append(rain * rain_to_mm_h); wspd.append(spd); wdir.append(ddir)
    rain_ds.close(); wind_ds.close()

    node_list = []
    for n in nodes:
        x, z = scene_xz(cfg, n["lat"], n["lon"])
        node_list.append({"y": n["y"], "x": n["x"], "lat": n["lat"], "lon": n["lon"], "terrain_m": n["terrain_m"],
                          "scene_x": round(x, 3), "scene_z": round(z, 3)})
    forcing = {
        "schema": "floodscene-export-1",
        "location_id": cfg["location_id"],
        "description": cfg.get("description", ""),
        "target": {"lat": lat0, "lon": lon0},
        "quantity": m["land_quantity"],
        "depth_unit": cfg["export"]["depth_unit"],
        "depth_decimals": decimals,
        "vertical_datum": m["vertical_datum"],
        "aoi": {"rows": rows, "cols": cols, "node_order": "row-major, rows from south to north, columns from west to east; same order as the hydrograph columns"},
        "nodes": node_list,
        "window": {"start_utc": t0.isoformat(), "end_utc": t1.isoformat(), "step_hours": step, "steps": len(times)},
        "time_convention": "each row pairs the water level at the labelled hour with the forcing value whose time stamp in the HRRR file lies nearest to that hour",
        "forcing_source": "%s; %s" % (fc.get("source", "HRRR"), sampling),
        "time_utc": times,
        "rain_mm_h": rain_mm_h,
        "wind_speed_mps": wspd,
        "wind_dir_deg": wdir,
        "provenance": {"config": cfg["_path"], "grid": sel["grid"], "rain_file": fc["rain_file"], "wind_file": fc["wind_file"],
                       "runs": [{"name": e["name"], "run_dir": e["run_dir"]} for e in cfg["experiments"]],
                       "created_utc": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")},
    }
    fname = forcing_name(cfg)
    with open(os.path.join(a.out, fname), "w") as f:
        json.dump(forcing, f, separators=(",", ":"))
    log.update({"forcing_file": fname, "sampling": sampling, "window": forcing["window"], "nodes": node_list})
    with open(os.path.join(a.out, "export_log.json"), "w") as f:
        json.dump(log, f, indent=2)
    print("done ->", a.out)


if __name__ == "__main__":
    main()

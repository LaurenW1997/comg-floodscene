#!/usr/bin/env python3
"""Export script (Section 3.4, steps 2 to 4).

Reads the nodes chosen by select_nodes.py, checks that every node is a land cell,
cuts the hourly model output of each experiment to the render window, and writes the
exported files that the headset application reads:

  <out>/Exp1_sfcheadsubrt_4pts.csv ... Exp4_...   ponded depth per node per hour, mm, 6 decimals
  <out>/ida_sites_all.json                        hourly wind speed, wind direction (blowing toward,
                                                  Eq. 2 and 3) and rainfall rate at the target area
  <out>/metadata.json                             node indices, coordinates, window, sources

The forcing comes from the HRRR files that forced the coupled model
(rain_20210801_20210930.nc with variables rain [kg m-2 s-1], rain_time, lat, lon and
UVwind_20210801_20210930.nc with Uwind, Vwind, wind_time, lat, lon; times are days since
1858-11-17). The nearest HRRR cell to (Lat0, Lon0) is used, the same rule as the file
deposited with the paper.

Usage (on the model server):
    python export_products.py --nodes aoi_nodes.json \
        --run Exp1=/path/0302_HOT_..._Manning_0.028 --run Exp2=/path/Exp2_nowind \
        --run Exp3=/path/Exp3_norain --run Exp4=/path/Exp4_riveronly \
        --forcing-dir /path/forcing_HRRR_2021 \
        --start 2021-08-29T00:00 --end 2021-09-02T00:00 \
        --location-id new_orleans_french_quarter --out exported
"""
import argparse, glob, json, math, os, re, warnings
from datetime import datetime, timezone
import numpy as np
import pandas as pd

warnings.filterwarnings("ignore", category=UserWarning)
MJD0 = datetime(1858, 11, 17, tzinfo=timezone.utc)
NY, NX = 2680, 5510


def as_yx(arr, ny=NY, nx=NX):
    arr = np.squeeze(np.asarray(arr))
    if arr.shape == (ny, nx):
        return arr
    if arr.T.shape == (ny, nx):
        return arr.T
    raise SystemExit("array shape %s matches neither (%d,%d) nor its transpose" % (arr.shape, ny, nx))


def wind_speed_dir(u, v):
    """Eq. (2) and (3): scalar speed and the direction the wind blows toward, degrees clockwise from north."""
    return math.sqrt(u * u + v * v), (math.degrees(math.atan2(u, v)) + 360.0) % 360.0


def hourly_files(run_dir, t0, t1):
    out = []
    for f in sorted(glob.glob(os.path.join(run_dir, "*_zeta_combined.nc"))):
        m = re.match(r"(\d{12})_zeta_combined\.nc$", os.path.basename(f))
        if not m:
            continue
        t = pd.Timestamp(datetime.strptime(m.group(1), "%Y%m%d%H%M"))
        if t0 <= t <= t1:
            out.append((t, f))
    return out


def read_field(path):
    import xarray as xr
    with xr.open_dataset(path, engine="netcdf4") as ds:
        return as_yx(ds["zeta_combined"].values)


def nearest_ij(lat, lon, lat0, lon0):
    d = (lat - lat0) ** 2 + (lon - lon0) ** 2
    j, i = np.unravel_index(int(np.argmin(d)), d.shape)
    return int(j), int(i)


def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--nodes", required=True, help="aoi_nodes.json from select_nodes.py")
    p.add_argument("--run", action="append", required=True, help="NAME=DIR, repeat for Exp1..Exp4")
    p.add_argument("--forcing-dir", default=None, help="directory holding rain_*.nc and UVwind_*.nc (HRRR)")
    p.add_argument("--rain-file", default=None, help="explicit HRRR rain file (overrides --forcing-dir)")
    p.add_argument("--wind-file", default=None, help="explicit HRRR UVwind file (overrides --forcing-dir)")
    p.add_argument("--on-model-grid", action="store_true",
                   help="the rain and wind files are already on the model grid (e.g. rain_on_roms.nc, wind_on_roms.nc); sample them at the nearest anchor node instead of searching a lat/lon cell")
    p.add_argument("--rain-var", default=None); p.add_argument("--u-var", default=None); p.add_argument("--v-var", default=None)
    p.add_argument("--rain-time-var", default=None); p.add_argument("--wind-time-var", default=None)
    p.add_argument("--start", default="2021-08-29T00:00"); p.add_argument("--end", default="2021-09-02T00:00")
    p.add_argument("--location-id", default="new_orleans_french_quarter")
    p.add_argument("--out", default="exported")
    a = p.parse_args(argv)
    import xarray as xr

    sel = json.load(open(a.nodes))
    nodes = sorted(((n["y"], n["x"]) for n in sel["nodes"]), key=lambda t: (t[0], t[1]))   # CSV column order: by row, then column
    info = {(n["y"], n["x"]): n for n in sel["nodes"]}
    for (y, x) in nodes:
        if info[(y, x)]["mask"] != 0:
            raise SystemExit("node (%d,%d) is not a land cell (mask=%d); zeta_combined there is an elevation, not a depth" % (y, x, info[(y, x)]["mask"]))
    runs = dict(r.split("=", 1) for r in a.run)
    t0, t1 = pd.Timestamp(a.start), pd.Timestamp(a.end)
    n_expected = int((t1 - t0) / pd.Timedelta(hours=1)) + 1
    os.makedirs(a.out, exist_ok=True)
    cols = ["y%d_x%d" % (y, x) for (y, x) in nodes]
    print("nodes (CSV column order):", cols)

    # ---- step 2: nodal hydrographs, one CSV per experiment
    summary, first_run_fields = {}, {}
    for name, d in runs.items():
        files = hourly_files(d, t0, t1)
        if len(files) != n_expected:
            raise SystemExit("%s: %d hourly files in window, expected %d" % (name, len(files), n_expected))
        rows = []
        for t, f in files:
            fld = read_field(f)
            rows.append([t] + [float(fld[y, x]) for (y, x) in nodes])
            if name == "Exp1":
                first_run_fields[t] = fld
        df = pd.DataFrame(rows, columns=["time"] + cols).set_index("time").sort_index()
        assert (df.index[1:] - df.index[:-1] == pd.Timedelta(hours=1)).all(), name + ": gap in hourly files"
        df_mm = (df * 1000.0).clip(lower=0.0)     # m -> mm, dry-cell noise clamped to zero
        out = os.path.join(a.out, "%s_sfcheadsubrt_4pts.csv" % name)
        df_mm.to_csv(out, float_format="%.6f", date_format="%Y-%m-%dT%H:%M")
        mean = df_mm.mean(axis=1)
        summary[name] = {"rows": int(len(df_mm)), "mean_depth_mm_start": round(float(mean.iloc[0]), 1),
                         "mean_depth_mm_end": round(float(mean.iloc[-1]), 1),
                         "node_max_mm": [round(float(v), 1) for v in df_mm.max()]}
        print("%s  %d rows  mean depth %.1f -> %.1f mm  -> %s" % (name, len(df_mm), mean.iloc[0], mean.iloc[-1], out))

    # ---- steps 3 and 4: forcing series at the target area and the JSON
    lat0, lon0 = sel["lat0"], sel["lon0"]
    def pick(explicit, pattern):
        if explicit:
            return explicit
        if not a.forcing_dir:
            raise SystemExit("give --forcing-dir or --rain-file/--wind-file")
        hits = sorted(glob.glob(os.path.join(a.forcing_dir, pattern)))
        if len(hits) != 1:
            raise SystemExit("expected one %s in %s, found %s" % (pattern, a.forcing_dir, hits or "none"))
        return hits[0]
    rain_file, wind_file = pick(a.rain_file, "rain_*.nc"), pick(a.wind_file, "UVwind_*.nc")
    print("HRRR files:", rain_file, wind_file)
    rain_ds = xr.open_dataset(rain_file, decode_times=False)
    wind_ds = xr.open_dataset(wind_file, decode_times=False)
    def find_var(ds, given, *keys):
        if given:
            return given
        names = list(ds.variables)
        exact = [v for v in names if v.lower() in keys]
        if len(exact) == 1:
            return exact[0]
        want_time = "time" in keys
        hits = [v for v in names if any(k in v.lower() for k in keys) and (("time" in v.lower()) == want_time)]
        if len(hits) != 1:
            raise SystemExit("cannot identify variable %s in %s; candidates %s (use the --*-var options)" % (keys, list(ds.variables), hits))
        return hits[0]
    rain_var = find_var(rain_ds, a.rain_var, "rain")
    rain_tvar = find_var(rain_ds, a.rain_time_var, "time")
    u_var = find_var(wind_ds, a.u_var, "uwind", "u_wind", "uwnd")
    v_var = find_var(wind_ds, a.v_var, "vwind", "v_wind", "vwnd")
    wind_tvar = find_var(wind_ds, a.wind_time_var, "time")
    print("variables: rain=%s(%s) u=%s v=%s (%s)" % (rain_var, rain_tvar, u_var, v_var, wind_tvar))
    yn, xn = sel["nearest"]["y"], sel["nearest"]["x"]
    if a.on_model_grid:
        for ds, var in ((rain_ds, rain_var), (wind_ds, u_var)):
            shp = tuple(ds[var].shape)
            if shp[-2:] != (NY, NX):
                raise SystemExit("%s has shape %s, expected (time, %d, %d) on the model grid" % (var, shp, NY, NX))
        jr = jw = yn; ir = iw = xn
        print("on-model-grid sampling at the nearest anchor node y=%d x=%d" % (yn, xn))
    else:
        jr, ir = nearest_ij(rain_ds["lat"].values, rain_ds["lon"].values, lat0, lon0)
        jw, iw = nearest_ij(wind_ds["lat"].values, wind_ds["lon"].values, lat0, lon0)
        print("HRRR cells: rain j=%d i=%d, wind j=%d i=%d" % (jr, ir, jw, iw))
    rain_time, wind_time = rain_ds[rain_tvar].values, wind_ds[wind_tvar].values
    mjd0, mjd1 = ((pd.Timestamp(x).to_pydatetime().replace(tzinfo=timezone.utc) - MJD0).total_seconds() / 86400.0 for x in (t0, t1))
    for nm, tv in (("rain", rain_time), ("wind", wind_time)):
        if tv.min() > mjd0 + 1 / 48 or tv.max() < mjd1 - 1 / 48:
            raise SystemExit("%s file covers MJD %.3f..%.3f but the window needs %.3f..%.3f; use the full-month files" % (nm, tv.min(), tv.max(), mjd0, mjd1))
    series = {"zeta_m": [], "rain_kg_m2_s": [], "rain_mm_h": [], "wind_speed_mps": [], "wind_dir_deg": []}
    times = []
    for t in sorted(first_run_fields):
        dt = t.to_pydatetime().replace(tzinfo=timezone.utc)
        mjd = (dt - MJD0).total_seconds() / 86400.0
        ti_r = int(np.argmin(np.abs(rain_time - mjd))); ti_w = int(np.argmin(np.abs(wind_time - mjd)))
        rain = float(rain_ds[rain_var][ti_r, jr, ir].values)
        u = float(wind_ds[u_var][ti_w, jw, iw].values); v = float(wind_ds[v_var][ti_w, jw, iw].values)
        spd, ddir = wind_speed_dir(u, v)
        times.append(int(dt.timestamp()))
        series["zeta_m"].append(float(first_run_fields[t][yn, xn]))
        series["rain_kg_m2_s"].append(rain); series["rain_mm_h"].append(rain * 3600.0)
        series["wind_speed_mps"].append(spd); series["wind_dir_deg"].append(ddir)
    rain_ds.close(); wind_ds.close()
    site = {"id": a.location_id, "lat": lat0, "lon": lon0, **series,
            "grid_angle_deg": info[(yn, xn)].get("grid_angle_deg")}
    out_json = {"metadata": {"runs": runs, "grid": sel["grid"], "rain_file": rain_file, "wind_file": wind_file, "forcing_sampling": ("model grid, nearest anchor node" if a.on_model_grid else "nearest HRRR cell to (Lat0, Lon0)"),
                             "created_utc": int(datetime.now(timezone.utc).timestamp()),
                             "time_window": {"start_utc": t0.isoformat(), "end_utc": t1.isoformat()},
                             "note": "97 hourly rows aligned 1:1 with Exp*_sfcheadsubrt_4pts.csv; zeta_m is the Exp1 value at the nearest node and is not used by the application; wind_dir_deg is the direction the wind blows toward"},
                "time_utc": times, "sites": [site]}
    with open(os.path.join(a.out, "ida_sites_all.json"), "w") as f:
        json.dump(out_json, f, separators=(",", ":"))
    with open(os.path.join(a.out, "metadata.json"), "w") as f:
        json.dump({"source": "zeta_combined (WRF-Hydro ponded depth at land cells), x1000 -> mm",
                   "grid": sel["grid"], "runs": runs, "selection": {k: sel[k] for k in ("lat0", "lon0", "dx_m", "dy_m", "dphi_deg", "dlambda_deg", "y_min", "y_max", "x_min", "x_max")},
                   "nodes": [{k: info[(y, x)][k] for k in ("y", "x", "lon", "lat", "land_elevation_m")} for (y, x) in nodes],
                   "window_utc": [str(t0), str(t1)], "summary": summary}, f, indent=2)
    print("done ->", a.out)


if __name__ == "__main__":
    main()

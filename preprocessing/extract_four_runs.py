# -*- coding: utf-8 -*-
"""
Extract the four forcing experiments (Exp1-Exp4) for the immersive-visualization paper.

  STAGE 0  diagnostics  : shapes, and the quantity class (ROMS elevation vs WRF-Hydro depth)
                          at every station and at the AOI nodes.
  table4_stations.csv    13 validation stations x 4 runs: peak level, peak timing, increment vs R4
  table5_targetblock.csv target block x 4 runs: peak, timing, duration, dNL
  figure8_timeseries.png water level at the target block for the four runs
  errorbudget_plane.csv  rigid-plane displacement term of the Section 4.3 error budget
  aoi_topography.csv     land elevation under the AOI, from the grid file

What zeta_combined is (from data_merge.m):
    mask_rho == 1  ->  ROMS zeta              : free-surface ELEVATION w.r.t. the model datum
    mask_rho == 0  ->  WRF-Hydro sfcheadsubrt : ponded DEPTH above the land surface (m)
Two physical quantities share one array. Differences BETWEEN runs are meaningful everywhere
(same cell, same quantity, same reference); ABSOLUTE values are only comparable across cells
of the same mask class. Increments relative to R4 are therefore the primary output, and the
mask class is carried alongside every number.

RUN ON comsrv6.
"""
import os, glob, warnings
import numpy as np
import pandas as pd
import xarray as xr
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
import matplotlib.dates as mdates
warnings.filterwarnings("ignore")

# ==================================================================== CONFIG
BASE = "/home/ywan245/result_analysis/nonlinear"

RUNS = {  # label -> directory holding *_zeta_combined.nc
    "R1_full":      os.path.join(BASE, "0302_HOT_Mississippi_combine_USACE_Verified_Manning_0.028"),
    "R2_nowind":    os.path.join(BASE, "Exp2_nowind"),
    "R3_norain":    os.path.join(BASE, "Exp3_norain"),
    "R4_riveronly": os.path.join(BASE, "Exp4_riveronly"),
}
BASELINE = "R4_riveronly"

GRID_FILE = "/home/ywan245/result_analysis/grid/levee-ed/100m_MS_USACE_Verified.nc"

# Written next to this script, so the outputs land wherever you keep it -- no mv needed.
OUTPUT_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "four_runs")

IDA_LANDFALL = pd.Timestamp("2021-08-29 16:55:00")
T0, T1 = pd.Timestamp("2021-08-25 00:00"), pd.Timestamp("2021-09-05 00:00")

# (y, x) from plot_validation_merged.py
MANUAL_IJ = {
    "8760721": (584, 4600), "8760922": (353, 4627), "8761724": (614, 4025),
    "8761305": (1249, 4273), "8761927": (1425, 3849), "8764227": (794, 2587),
    "8764044": (1010, 2765), "8761955": (1321, 3828), "8764314": (693, 2626),
    "07374525": (1236, 3979), "07374000": (1877, 2806),
    "07375230": (1820, 3807), "301141089320300": (1584, 4387),
}
STATIONS = [
    ("coastal", "8761724", "Grand Isle, LA"),
    ("coastal", "8761305", "Shell Beach, LA"),
    ("coastal", "8761927", "New Canal Station, LA"),
    ("coastal", "8764227", "LAWMA, Amerada Pass, LA"),
    ("coastal", "8764314", "Eugene Island, LA"),
    ("coastal", "8764044", "Berwick, LA"),
    ("coastal", "07375230", "Tchefuncte R. at Madisonville"),
    ("coastal", "301141089320300", "East Pearl R. at Claiborne"),
    ("river", "8760721", "Pilottown, LA"),
    ("river", "8760922", "Pilots Station East, LA"),
    ("river", "07374525", "MS River at Belle Chasse"),
    ("river", "8761955", "Carrollton, LA"),
    ("river", "07374000", "MS River at Baton Rouge"),
]

# Target block: Bourbon St x Iberville St, the AOI exported to Unity.
TARGET_LONLAT = (-90.0692, 29.9548)
TARGET_IJ0 = None          # (y, x) of the AOI corner, if known; else nearest neighbour
AOI_N = 2                  # 2 -> 2x2 ; raise if the AOI is expanded (Section 4.2, TBD-9)

WET_THRESHOLD = 0.05       # m, for "duration of inundation" at the target block
# The window exported to Unity. Stats inside it are what the headset can show; Table 5 keeps
# the full-simulation numbers, and the paper states how much of the plateau the window reaches.
RENDER_T0, RENDER_T1 = pd.Timestamp("2021-08-29 00:00"), pd.Timestamp("2021-09-02 00:00")
APPLY_WETDRY_ADJUST = True # zeta+h / zeta-h correction, as in plot_validation_merged.py


# ==================================================================== helpers
def open_run(d):
    """Files carry no time dimension; the timestamp is the filename prefix."""
    files = sorted(glob.glob(os.path.join(d, "*_zeta_combined.nc")))
    if not files:
        raise FileNotFoundError("no *_zeta_combined.nc in " + d)
    times, arrs = [], []
    for f in files:
        t = pd.to_datetime(os.path.basename(f).split("_")[0], format="%Y%m%d%H%M")
        if not (T0 <= t <= T1):
            continue
        times.append(t)
        arrs.append(xr.open_dataset(f, engine="netcdf4")["zeta_combined"])
    if not arrs:
        raise RuntimeError("no files inside the analysis window in " + d)
    da = xr.concat(arrs, dim="time").assign_coords(time=np.array(times, dtype="datetime64[ns]"))
    return da.sortby("time"), len(files)


def normalise_dims(da):
    ren = {}
    if "eta_rho" in da.dims: ren["eta_rho"] = "y"
    if "xi_rho" in da.dims: ren["xi_rho"] = "x"
    da = da.rename(ren) if ren else da
    if da.dims[-2:] != ("y", "x"):
        d = [k for k in da.dims if k != "time"]
        da = da.rename({d[0]: "y", d[1]: "x"})
    return da


def as_yx(arr, ny, nx):
    """Return arr oriented (y, x)."""
    arr = np.squeeze(np.asarray(arr))
    if arr.shape == (ny, nx):
        return arr
    if arr.T.shape == (ny, nx):
        return arr.T
    raise SystemExit("grid array shape %s matches neither (%d,%d) nor its transpose"
                     % (arr.shape, ny, nx))


def peak_stats(s):
    s = s.dropna()
    return (np.nan, pd.NaT) if s.empty else (float(s.max()), s.idxmax())


# ==================================================================== stage 0
os.makedirs(OUTPUT_DIR, exist_ok=True)
print("=" * 78)
print("STAGE 0  diagnostics")
print("=" * 78)

data, ntot = {}, {}
for k, d in RUNS.items():
    da, nf = open_run(d)
    da = normalise_dims(da)
    data[k], ntot[k] = da, nf
    print(f"  {k:13s} files={nf:5d}  in-window={da.sizes['time']:5d}  shape={tuple(da.shape)}")

shp = {k: tuple(v.shape[-2:]) for k, v in data.items()}
if len(set(shp.values())) != 1:
    raise SystemExit("runs disagree on grid shape: %s" % shp)
NY, NX = list(shp.values())[0]

grid = xr.open_dataset(GRID_FILE)
mask = as_yx(grid["mask_rho"].values, NY, NX)
h = as_yx(grid["h"].values, NY, NX)
lat = as_yx(grid["lat_rho"].values, NY, NX)
lon = as_yx(grid["lon_rho"].values, NY, NX)
print(f"\n  grid  : {os.path.basename(GRID_FILE)}   mask_rho/h aligned to (y={NY}, x={NX})")
print(f"  cells : ocean (mask=1) {int((mask == 1).sum()):,}   land (mask=0) {int((mask == 0).sum()):,}")


def cls_of(mv):
    return "ROMS elevation" if mv == 1 else "WRF-Hydro depth"


print("\n  station index check (y, x) and quantity class:")
for grp, sid, name in STATIONS:
    yi, xi = MANUAL_IJ[sid]
    ok = (0 <= yi < NY) and (0 <= xi < NX)
    mv = int(mask[yi, xi]) if ok else -1
    print(f"    {grp:7s} {sid:16s} ({yi:5d},{xi:5d})  in-range={ok}  mask={mv}  "
          f"-> {cls_of(mv):16s} {name}")

# locate the target block
if TARGET_IJ0 is not None:
    y0, x0 = TARGET_IJ0
else:
    d2 = (lon - TARGET_LONLAT[0]) ** 2 + (lat - TARGET_LONLAT[1]) ** 2
    y0, x0 = [int(v) for v in np.unravel_index(np.argmin(d2), d2.shape)]
    print(f"\n  target block: (y,x)=({y0},{x0})  lon={lon[y0, x0]:.5f} lat={lat[y0, x0]:.5f}")

AOI = [(y0 + a, x0 + b) for a in range(AOI_N) for b in range(AOI_N)]
print(f"  AOI nodes ({AOI_N}x{AOI_N}):")
classes = set()
for (yi, xi) in AOI:
    mv = int(mask[yi, xi])
    classes.add(mv)
    print(f"    ({yi:5d},{xi:5d})  mask={mv}  -> {cls_of(mv)}   h={float(h[yi, xi]):+.2f} m")
if len(classes) > 1:
    print("\n  *** WARNING: the AOI straddles the ROMS/WRF-Hydro boundary.")
    print("      The IDW of Section 3.4 would average a free-surface ELEVATION against a")
    print("      ponded DEPTH. Move the AOI fully onto one side, or convert one onto the")
    print("      other's reference before interpolating.")
else:
    only = classes.pop()
    print(f"\n  AOI is uniform: every node carries {cls_of(only)}.")
    print("  -> the IDW interpolates a single quantity; Sections 2.2/2.4/3.3 must name it.")

# land elevation under the AOI (h is depth positive down, so land elevation = -h)
elev = np.array([-float(h[yi, xi]) for (yi, xi) in AOI])
print("\n  land elevation under the AOI (-h, m): " + ", ".join("%.2f" % e for e in elev))
print("  relief across the AOI: %.2f m (min %.2f, max %.2f)" % (elev.max() - elev.min(),
                                                               elev.min(), elev.max()))
print("  -> compare against the vertical relief of the Unity city model (TBD-24).")
pd.DataFrame({"y": [a for a, _ in AOI], "x": [b for _, b in AOI],
              "mask": [int(mask[a, b]) for a, b in AOI],
              "h_m": [float(h[a, b]) for a, b in AOI],
              "land_elevation_m": elev}).to_csv(
    os.path.join(OUTPUT_DIR, "aoi_topography.csv"), index=False)


# ==================================================================== extract
def raw_at(da, yi, xi):
    """zeta_combined as stored: ROMS free-surface elevation at mask==1, WRF-Hydro ponded
    depth above the local land surface at mask==0."""
    return pd.Series(np.asarray(da.isel(y=yi, x=xi).values, dtype=float),
                     index=pd.DatetimeIndex(np.asarray(da["time"].values)))


def to_elevation(s, yi, xi):
    """Put a cell on the model vertical datum, as done for the published validation.
    Land elevation is -h, so a ponded depth d becomes an elevation d - h."""
    if not APPLY_WETDRY_ADJUST:
        return s
    m, hh = int(mask[yi, xi]), float(h[yi, xi])
    if m == 1 and hh < 0:
        return s + hh
    if m == 0 and hh >= 0:
        return s - hh
    return s


def series_at(da, yi, xi):
    return to_elevation(raw_at(da, yi, xi), yi, xi)


print("\n" + "=" * 78)
print("STAGE 1  stations")
print("=" * 78)
rows = []
for grp, sid, name in STATIONS:
    yi, xi = MANUAL_IJ[sid]
    rec = {"group": grp, "station_id": sid, "station": name, "y": yi, "x": xi,
           "mask": int(mask[yi, xi]), "quantity": cls_of(int(mask[yi, xi]))}
    series = {k: series_at(data[k], yi, xi) for k in RUNS}
    for k, s in series.items():
        rec[f"peak_{k}"], rec[f"tpeak_{k}"] = peak_stats(s)
    base = rec[f"peak_{BASELINE}"]
    for k in RUNS:
        rec[f"d_{k}_vs_R4"] = rec[f"peak_{k}"] - base
    rows.append(rec)
    print(f"  {name:32s} peak R1={rec['peak_R1_full']:7.3f}  "
          f"dR1={rec['d_R1_full_vs_R4']:+.3f}  dR2={rec['d_R2_nowind_vs_R4']:+.3f}  "
          f"dR3={rec['d_R3_norain_vs_R4']:+.3f}")

t4 = pd.DataFrame(rows)
t4.to_csv(os.path.join(OUTPUT_DIR, "table4_stations.csv"), index=False)
print("\n  group means of the increment relative to R4 (m):")
for grp in ("coastal", "river"):
    sub = t4[t4["group"] == grp]
    print(f"    {grp:8s} n={len(sub):2d}  R1={sub['d_R1_full_vs_R4'].mean():+.3f}  "
          f"R2 no-wind={sub['d_R2_nowind_vs_R4'].mean():+.3f}  "
          f"R3 no-rain={sub['d_R3_norain_vs_R4'].mean():+.3f}")

# ==================================================================== target
print("\n" + "=" * 78)
print("STAGE 2  target block")
print("=" * 78)
# Two views of the same cells. depth_* is what "how deep is the street" means; elev_* is
# the water surface on the model datum, comparable with the gauge stations of Stage 1.
node_depth = {k: {ij: raw_at(data[k], *ij) for ij in AOI} for k in RUNS}
node_series = {k: {ij: to_elevation(node_depth[k][ij], *ij) for ij in AOI} for k in RUNS}
depth = {k: pd.concat(node_depth[k].values(), axis=1).mean(axis=1) for k in RUNS}
block = {k: pd.concat(node_series[k].values(), axis=1).mean(axis=1) for k in RUNS}

base_d = peak_stats(depth[BASELINE])[0]
base_e = peak_stats(block[BASELINE])[0]
trows = []
for k in RUNS:
    pd_, td = peak_stats(depth[k])
    pe, te = peak_stats(block[k])
    trows.append({"run": k,
                  "peak_depth_m": pd_, "t_peak_depth": td,
                  "d_depth_vs_R4": pd_ - base_d,
                  "peak_elev_m": pe, "t_peak_elev": te,
                  "d_elev_vs_R4": pe - base_e,
                  "hours_depth_above_%.2fm" % WET_THRESHOLD:
                      float((depth[k] > WET_THRESHOLD).sum())})
t5 = pd.DataFrame(trows)

dnl_d = depth["R1_full"] - (depth["R2_nowind"] + depth["R3_norain"] - depth[BASELINE])
t5.loc[len(t5)] = {"run": "dNL = R1-(R2+R3-R4)", "peak_depth_m": float(dnl_d.max()),
                   "t_peak_depth": dnl_d.idxmax(), "d_depth_vs_R4": np.nan,
                   "peak_elev_m": np.nan, "t_peak_elev": pd.NaT, "d_elev_vs_R4": np.nan,
                   "hours_depth_above_%.2fm" % WET_THRESHOLD: np.nan}
t5.to_csv(os.path.join(OUTPUT_DIR, "table5_targetblock.csv"), index=False)
print(t5.to_string(index=False))
print("\n  attribution at the target block (peak ponded depth, m):")
print("    rain only  (R2 - R4) = %+.4f" % (peak_stats(depth['R2_nowind'])[0] - base_d))
print("    wind only  (R3 - R4) = %+.4f" % (peak_stats(depth['R3_norain'])[0] - base_d))
print("    full       (R1 - R4) = %+.4f" % (peak_stats(depth['R1_full'])[0] - base_d))
# block time series (depth and elevation), so the render-window figures are reproducible
ts = pd.DataFrame({**{f"depth_{k}": depth[k] for k in RUNS}, **{f"elev_{k}": block[k] for k in RUNS}})
ts.index.name = "time_utc"
ts.to_csv(os.path.join(OUTPUT_DIR, "targetblock_timeseries.csv"))

win = ts.loc[RENDER_T0:RENDER_T1]
print("\n  render window %s -> %s (%d h):" % (RENDER_T0, RENDER_T1, len(win) - 1))
for k in RUNS:
    d = win[f"depth_{k}"]
    full = float(depth[k].max())
    print("    %-13s depth at window end %.3f m | window max %.3f m | full-run max %.3f m | "
          "window reaches %3.0f%% of plateau" % (k, d.iloc[-1], d.max(), full,
                                                 100 * d.max() / full if full > 1e-6 else 0))
r1 = win["depth_R1_full"].gt(WET_THRESHOLD)
print("    R1 first exceeds %.2f m at: %s" % (WET_THRESHOLD, r1.idxmax() if r1.any() else None))

print("\n  ponded depth range at the block: %.3f to %.3f m"
      % (min(float(b.min()) for b in depth.values()),
         max(float(b.max()) for b in depth.values())))
if t5.loc[t5['run'] == 'R1_full', 't_peak_depth'].iloc[0] >= T1 - pd.Timedelta(hours=2):
    print("  NOTE: the peak falls at the end of the record -- ponded water has not drained.")
    print("        Consistent with surface-runoff-only modelling (no drainage network).")

# ==================================================================== fig 8
fig, ax = plt.subplots(figsize=(11, 4.2))
style = {"R1_full": ("black", "-", "R1 full forcing"),
         "R2_nowind": ("tab:red", "-", "R2 wind removed"),
         "R3_norain": ("tab:blue", "--", "R3 precipitation removed"),
         "R4_riveronly": ("0.55", ":", "R4 both removed")}
for k, (c, ls, lab) in style.items():
    ax.plot(block[k].index, block[k].values, color=c, ls=ls, lw=2.0, label=lab)
ax.axvspan(RENDER_T0, RENDER_T1, color="gold", alpha=0.18, lw=0, label="Rendered window")
ax.axvline(IDA_LANDFALL, color="green", ls="--", lw=1.6, label="Ida landfall")
ax.set_xlim(T0, T1)
ax.set_ylabel("Water level at target block (m)", fontsize=12)
ax.set_xlabel("Date (2021, UTC)", fontsize=12)
ax.grid(True, ls=":", alpha=0.4)
loc = mdates.AutoDateLocator(minticks=5, maxticks=9)
ax.xaxis.set_major_locator(loc)
ax.xaxis.set_major_formatter(mdates.ConciseDateFormatter(loc))
ax.legend(fontsize=10, ncol=2, framealpha=0.95)
fig.tight_layout()
for ext in ("png", "pdf"):
    fig.savefig(os.path.join(OUTPUT_DIR, "figure8_targetblock_timeseries." + ext),
                dpi=300, bbox_inches="tight", facecolor="white")
plt.close(fig)
print("\n  wrote figure8_targetblock_timeseries.png/pdf")

# ============================================== error budget: rigid-plane term
# Eq. (5) renders the volume as one horizontal plane at the mean of the AOI nodes.
# The displacement error is each node's departure from that plane.
print("\n" + "=" * 78)
print("STAGE 3  rigid-plane displacement term (Section 4.3)")
print("=" * 78)
# A dry node's "water surface elevation" is just its ground elevation, so including dry
# nodes measures terrain relief rather than any property of the rendered water surface.
# The residual is therefore evaluated only where every AOI node is actually wet.
erows = []
for k in RUNS:
    elev = pd.concat(node_series[k].values(), axis=1)
    dep = pd.concat(node_depth[k].values(), axis=1)
    wet = (dep > WET_THRESHOLD)
    any_wet = wet.any(axis=1)
    n_any, n_all = int(any_wet.sum()), int(wet.all(axis=1).sum())
    if n_any == 0:
        erows.append({"run": k, "steps_any_wet": 0, "steps_all_wet": 0,
                      "mean_wet_nodes": 0.0, "rmse_m": np.nan, "max_abs_m": np.nan})
        continue
    # Eq. (5) builds one plane from ALL anchor nodes; the error is how far the model's
    # water surface sits from that plane, measured only where the model says water exists.
    plane = elev.mean(axis=1)
    resid = elev.sub(plane, axis=0).where(wet).values
    resid = resid[~np.isnan(resid)]
    erows.append({"run": k, "steps_any_wet": n_any, "steps_all_wet": n_all,
                  "mean_wet_nodes": float(wet.sum(axis=1)[any_wet].mean()),
                  "rmse_m": float(np.sqrt((resid ** 2).mean())),
                  "max_abs_m": float(np.abs(resid).max())})
eb = pd.DataFrame(erows)
eb["rmse_cm"] = eb["rmse_m"] * 100
eb["max_abs_cm"] = eb["max_abs_m"] * 100
eb.to_csv(os.path.join(OUTPUT_DIR, "errorbudget_plane.csv"), index=False)
print(eb.to_string(index=False))
print("\n  (for reference, the standard deviation of the AOI terrain is %.3f m --"
      % float(np.std([-float(h[a, b]) for a, b in AOI])))
print("   if a run's RMSE equals that, the residual is terrain, not water surface.)")
r1 = eb.loc[eb["run"] == "R1_full", "rmse_cm"].iloc[0]
if np.isfinite(r1):
    print("\n  -> Section 4.3 term (iii), rigid-plane displacement: %.1f cm RMSE (R1)" % r1)
    mw = eb.loc[eb["run"] == "R1_full", "mean_wet_nodes"].iloc[0]
    print("     mean number of wet AOI nodes when any is wet: %.2f of %d" % (mw, len(AOI)))
    if mw < len(AOI) - 0.01:
        print("     The AOI nodes are NOT uniformly wet: the model resolves a wet-dry")
        print("     contrast within the block, driven by %.2f m of terrain relief across it."
              % (max(-float(h[a, b]) for a, b in AOI) - min(-float(h[a, b]) for a, b in AOI)))
        print("     -> Section 3.4 must say the mask carries real wet-dry contrast at the")
        print("        model's 100 m scale, not that it carries none.")
else:
    print("\n  -> no timestep has any AOI node wet; lower WET_THRESHOLD.")

# per-node wetness detail, so the Section 3.4 wording can be pinned to the data
print("\n  per-node peak ponded depth (m), R1:")
for (yi, xi) in AOI:
    d = node_depth["R1_full"][(yi, xi)]
    print("    (%5d,%5d)  ground %+.2f m   peak depth %.3f m   hours>%.2fm %5.0f"
          % (yi, xi, -float(h[yi, xi]), float(d.max()), WET_THRESHOLD,
             float((d > WET_THRESHOLD).sum())))

# ---------------------------------------------- per-station nonlinear residual
print("\n" + "=" * 78)
print("STAGE 4  nonlinear residual per station")
print("=" * 78)
nl = []
for grp, sid, name in STATIONS:
    yi, xi = MANUAL_IJ[sid]
    s = {k: series_at(data[k], yi, xi) for k in RUNS}
    d = s["R1_full"] - (s["R2_nowind"] + s["R3_norain"] - s[BASELINE])
    nl.append({"group": grp, "station": name,
               "wind_only_m": peak_stats(s["R3_norain"])[0] - peak_stats(s[BASELINE])[0],
               "rain_only_m": peak_stats(s["R2_nowind"])[0] - peak_stats(s[BASELINE])[0],
               "full_m": peak_stats(s["R1_full"])[0] - peak_stats(s[BASELINE])[0],
               "dNL_peak_m": float(d.max()), "dNL_at_R1_peak_m": float(d.loc[peak_stats(s["R1_full"])[1]])})
nldf = pd.DataFrame(nl)
nldf["dNL_from_peaks_m"] = nldf["full_m"] - (nldf["wind_only_m"] + nldf["rain_only_m"])
nldf.to_csv(os.path.join(OUTPUT_DIR, "nonlinear_residual.csv"), index=False)
print(nldf.to_string(index=False))
for grp in ("coastal", "river"):
    sub = nldf[nldf["group"] == grp]
    print(f"  {grp:8s} mean wind={sub['wind_only_m'].mean():+.3f}  "
          f"rain={sub['rain_only_m'].mean():+.3f}  full={sub['full_m'].mean():+.3f}  "
          f"dNL={sub['dNL_from_peaks_m'].mean():+.3f}")
print("\n[done] outputs in", OUTPUT_DIR)

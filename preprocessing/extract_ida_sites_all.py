#!/usr/bin/env python3
"""
Extract ROMS coupled hourly zeta and match HRRR forcing rain and wind to a set of sites,
then export to a light json for visionOS.

Assumptions:
- ROMS zeta is in many files like 202108250000_zeta_combined.nc
- ROMS grid is in one file with lat_rho, lon_rho, angle
- Forcing is in files:
    rain_20210801_20210930.nc
    UVwind_20210801_20210930.nc
  with variables rain, Uwind, Vwind and time in "days since 1858-11-17 00:00:00"
- We only keep data between 2021-08-25 00:00 UTC and 2021-09-05 23:00 UTC
"""

import argparse
import json
import math
import re
import warnings
from datetime import datetime, timezone
from pathlib import Path

import numpy as np
import xarray as xr


# xarray 会因为网格文件里有重复维名字出警告,我们可以先压掉
warnings.filterwarnings("ignore", category=UserWarning)


# ---------------------------------------------------------------------------
# 0. user sites
SITES = {
    "baton_rouge_lsu": (30.41, -91.18),
    "new_orleans_french_quarter": (29.9548, -90.0692),
}
# ---------------------------------------------------------------------------

# time window
START_TS = datetime(2021, 8, 28, 0, 0, 0, tzinfo=timezone.utc)
END_TS = datetime(2021, 8, 31, 0, 0, 0, tzinfo=timezone.utc)

MJD0 = datetime(1858, 11, 17, 0, 0, 0, tzinfo=timezone.utc)


def dt_to_mjd(dt: datetime) -> float:
    delta = dt - MJD0
    return delta.total_seconds() / 86400.0


def load_roms_grid(grid_path: Path):
    ds = xr.open_dataset(grid_path)
    lat = ds["lat_rho"].values
    lon = ds["lon_rho"].values
    angle = ds["angle"].values if "angle" in ds.variables else None
    ds.close()
    return lat, lon, angle


def find_ij(lat: np.ndarray, lon: np.ndarray, target_lat: float, target_lon: float):
    dist = (lat - target_lat) ** 2 + (lon - target_lon) ** 2
    j, i = np.unravel_index(np.argmin(dist), dist.shape)
    return int(j), int(i)


def list_zeta_files(zeta_dir: Path, pattern: str = r"(\d{12})_zeta_combined\.nc$"):
    files = sorted(zeta_dir.glob("*_zeta_combined.nc"))
    regex = re.compile(pattern)
    records = []
    for f in files:
        m = regex.search(f.name)
        if not m:
            continue
        dt = datetime.strptime(m.group(1), "%Y%m%d%H%M").replace(tzinfo=timezone.utc)
        if dt < START_TS or dt > END_TS:
            continue
        records.append((dt, f))
    records.sort(key=lambda x: x[0])
    return records


def load_forcing_rain(rain_path: Path):
    # 這裡關掉時間解碼,就能拿到純數字的 MJD 天數
    ds = xr.open_dataset(rain_path, decode_times=False)
    rain_time = ds["rain_time"].values  # float days since 1858-11-17
    lat = ds["lat"].values
    lon = ds["lon"].values
    return ds, rain_time, lat, lon


def load_forcing_wind(wind_path: Path):
    ds = xr.open_dataset(wind_path, decode_times=False)
    wind_time = ds["wind_time"].values
    lat = ds["lat"].values
    lon = ds["lon"].values
    return ds, wind_time, lat, lon


def find_nearest_time_idx(time_array: np.ndarray, target_mjd: float) -> int:
    # time_array 是 float, target_mjd 也是 float,可以直接減
    idx = int(np.argmin(np.abs(time_array - target_mjd)))
    return idx


def extract(
    grid_path: Path,
    zeta_dir: Path,
    forcing_dir: Path,
    out_path: Path,
):
    print(f"[info] loading ROMS grid {grid_path}")
    roms_lat, roms_lon, roms_angle = load_roms_grid(grid_path)

    print("[info] building site index on ROMS grid")
    site_roms_idx = {}
    for name, (la, lo) in SITES.items():
        j, i = find_ij(roms_lat, roms_lon, la, lo)
        site_roms_idx[name] = (j, i)
        print(f"  ROMS site {name}: lat={la} lon={lo} -> j={j} i={i}")

    print(f"[info] listing zeta files under {zeta_dir}")
    time_files = list_zeta_files(zeta_dir)
    if not time_files:
        raise RuntimeError("No zeta files found in the target time window")
    print(f"[info] found {len(time_files)} hourly zeta files")

    rain_path = forcing_dir / "rain_20210801_20210930.nc"
    wind_path = forcing_dir / "UVwind_20210801_20210930.nc"

    print(f"[info] loading forcing rain {rain_path}")
    rain_ds, rain_time, rain_lat, rain_lon = load_forcing_rain(rain_path)
    print(f"[info] loading forcing wind {wind_path}")
    wind_ds, wind_time, wind_lat, wind_lon = load_forcing_wind(wind_path)

    print("[info] building site index on forcing grid")
    site_forcing_idx = {}
    for name, (la, lo) in SITES.items():
        jr, ir = find_ij(rain_lat, rain_lon, la, lo)
        jw, iw = find_ij(wind_lat, wind_lon, la, lo)
        site_forcing_idx[name] = {
            "rain": (jr, ir),
            "wind": (jw, iw),
        }
        print(f"  forcing site {name}: rain j={jr} i={ir}, wind j={jw} i={iw}")

    out_obj = {
        "metadata": {
            "roms_zeta_dir": str(zeta_dir),
            "roms_grid": str(grid_path),
            "forcing_dir": str(forcing_dir),
            "created_utc": int(datetime.now(timezone.utc).timestamp()),
            "time_window": {
                "start_utc": START_TS.isoformat(),
                "end_utc": END_TS.isoformat(),
            },
        },
        "time_utc": [],
        "sites": [],
    }

    site_series = {}
    for name in SITES.keys():
        site_series[name] = {
            "zeta_m": [],
            "rain_kg_m2_s": [],
            "rain_mm_h": [],
            "wind_speed_mps": [],
            "wind_dir_deg": [],
            "grid_angle_deg": float(
                roms_angle[site_roms_idx[name][0], site_roms_idx[name][1]]
            )
            if roms_angle is not None
            else None,
        }

    print("[info] start extraction loop")
    for idx, (dt, zeta_path) in enumerate(time_files):
        if idx % 12 == 0:
            print(f"  {idx}/{len(time_files)} {dt.isoformat()} -> {zeta_path.name}")

        target_mjd = dt_to_mjd(dt)
        rain_ti = find_nearest_time_idx(rain_time, target_mjd)
        wind_ti = find_nearest_time_idx(wind_time, target_mjd)

        zeta_ds = xr.open_dataset(zeta_path)
        zeta_arr = zeta_ds["zeta_combined"].values

        out_obj["time_utc"].append(int(dt.timestamp()))

        for name in SITES.keys():
            j_roms, i_roms = site_roms_idx[name]
            zeta_val = float(zeta_arr[j_roms, i_roms])

            j_rain, i_rain = site_forcing_idx[name]["rain"]
            rain_val = float(rain_ds["rain"][rain_ti, j_rain, i_rain].values)
            rain_mm_h = rain_val * 3600.0

            j_wind, i_wind = site_forcing_idx[name]["wind"]
            u = float(wind_ds["Uwind"][wind_ti, j_wind, i_wind].values)
            v = float(wind_ds["Vwind"][wind_ti, j_wind, i_wind].values)
            wind_speed = math.sqrt(u * u + v * v)
            wind_dir = (math.degrees(math.atan2(u, v)) + 360.0) % 360.0

            site_series[name]["zeta_m"].append(zeta_val)
            site_series[name]["rain_kg_m2_s"].append(rain_val)
            site_series[name]["rain_mm_h"].append(rain_mm_h)
            site_series[name]["wind_speed_mps"].append(wind_speed)
            site_series[name]["wind_dir_deg"].append(wind_dir)

        zeta_ds.close()

    print("[info] closing forcing datasets")
    rain_ds.close()
    wind_ds.close()

    print("[info] attach site series to output")
    for name, (la, lo) in SITES.items():
        out_obj["sites"].append(
            {
                "id": name,
                "lat": la,
                "lon": lo,
                "zeta_m": site_series[name]["zeta_m"],
                "rain_kg_m2_s": site_series[name]["rain_kg_m2_s"],
                "rain_mm_h": site_series[name]["rain_mm_h"],
                "wind_speed_mps": site_series[name]["wind_speed_mps"],
                "wind_dir_deg": site_series[name]["wind_dir_deg"],
                "grid_angle_deg": site_series[name]["grid_angle_deg"],
            }
        )

    print(f"[info] writing json to {out_path}")
    out_path.write_text(json.dumps(out_obj))
    print("[info] done")


def build_arg_parser():
    p = argparse.ArgumentParser(
        description="Extract ROMS zeta and match HRRR rain and wind to sites."
    )
    p.add_argument(
        "--grid",
        required=True,
        type=Path,
        help="Path to ROMS grid file",
    )
    p.add_argument(
        "--zeta-dir",
        required=True,
        type=Path,
        help="Directory that contains *_zeta_combined.nc",
    )
    p.add_argument(
        "--forcing-dir",
        required=True,
        type=Path,
        help="Directory that contains rain_20210801_20210930.nc and UVwind_20210801_20210930.nc",
    )
    p.add_argument(
        "--out",
        required=True,
        type=Path,
        help="Output json path",
    )
    return p


def main():
    parser = build_arg_parser()
    args = parser.parse_args()
    extract(
        grid_path=args.grid,
        zeta_dir=args.zeta_dir,
        forcing_dir=args.forcing_dir,
        out_path=args.out,
    )


if __name__ == "__main__":
    main()


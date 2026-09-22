import os, json, glob
import numpy as np
import xarray as xr
from tqdm import tqdm
import imageio.v3 as iio
from math import cos, radians

# ========= 配置区 =========
GRID_NC = "/home/ywan245/result_analysis/grid/Fulldom_hires_mod_withlevee_smoothed.nc"
NC_DIR  = "/home/ywan245/Louisiana_output/HRRR_HOT/HYDROOUT"
OUT_DIR = "/home/ywan245/VR/export/bourbon_sfh"  # 可改

# Bourbon Street 附近的近似中心点（WGS84）
CENTER_LON, CENTER_LAT = -90.0659, 29.9595

# 缓冲尺寸（米）。建议先用 600~1200m 量级试试看；VR里会更直观
BUFFER_M_EW = 800   # 东西向缓冲（米）
BUFFER_M_NS = 400   # 南北向缓冲（米）

# 额外在像素上再扩几个像元，便于可视化
PAD_PIX = 20

# 输出 PNG16（量化时的策略）
CLAMP_NEGATIVE_TO_ZERO = True
# ========= 配置区 =========


def meters_to_degrees(lat_deg: float, dx_m: float, dy_m: float):
    """把米级偏移换算为经纬度偏移（近似）。"""
    # 1度纬度 ≈ 111000 m；1度经度 ≈ 111000 * cos(lat)
    dlat = dy_m / 111000.0
    dlon = dx_m / (111000.0 * max(1e-6, cos(radians(lat_deg))))
    return dlon, dlat

def main():
    os.makedirs(OUT_DIR, exist_ok=True)

    # 读取格网
    grid = xr.open_dataset(GRID_NC)
    lat = grid["LATITUDE"].values  # (y,x)
    lon = grid["LONGITUDE"].values # (y,x)
    ny, nx = lat.shape

    # 计算经纬度范围
    dlon, dlat = meters_to_degrees(CENTER_LAT, BUFFER_M_EW, BUFFER_M_NS)
    lon_min, lon_max = CENTER_LON - dlon, CENTER_LON + dlon
    lat_min, lat_max = CENTER_LAT - dlat, CENTER_LAT + dlat

    # 找到在框内的像元
    in_box = (lon >= lon_min) & (lon <= lon_max) & (lat >= lat_min) & (lat <= lat_max)
    ys, xs = np.where(in_box)
    if len(xs) == 0:
        raise RuntimeError("经纬度窗口为空，请调大 BUFFER_M_EW/NS 或检查中心点。")

    y0, y1 = int(max(0, ys.min()-PAD_PIX)), int(min(ny-1, ys.max()+PAD_PIX))
    x0, x1 = int(max(0, xs.min()-PAD_PIX)), int(min(nx-1, xs.max()+PAD_PIX))
    sub_h, sub_w = y1 - y0 + 1, x1 - x0 + 1
    print(f"Window (y:{y0}-{y1}, x:{x0}-{x1}) -> size {sub_w}x{sub_h} pixels")

    # 扫描小时文件
    files = sorted(glob.glob(os.path.join(NC_DIR, "*.nc")))
    if not files:
        raise RuntimeError(f"未找到小时 nc 文件：{NC_DIR}")

    frames = []
    times  = []
    vmax   = 1.0

    for fp in tqdm(files, desc="Reading sfcheadsubrt"):
        ds = xr.open_dataset(fp)
        # 每个文件 time=1，取 sfcheadsubrt[0, y0:y1, x0:x1]
        a = ds["sfcheadsubrt"].isel(time=0, y=slice(y0, y1+1), x=slice(x0, x1+1)).astype(np.float32).values
        if CLAMP_NEGATIVE_TO_ZERO:
            np.maximum(a, 0, out=a)
        frames.append(np.nan_to_num(a, nan=0.0))
        # 尝试解析时间
        if "time" in ds:
            t = ds["time"].values[0]
            times.append(np.datetime_as_string(t, unit="h"))
        else:
            times.append(os.path.basename(fp))
        vmax = max(vmax, float(np.nanmax(a)))
        ds.close()

    data = np.stack(frames, axis=0)  # (T,H,W)
    T = data.shape[0]
    print(f"Collected {T} frames. vmax={vmax:.3f} mm")

    # 量化到 uint16 并写 PNG + metadata
    scale_mm_per_uint = vmax / 65535.0
    meta = {
        "width": int(sub_w),
        "height": int(sub_h),
        "frames": int(T),
        "unit": "mm",
        "scale_mm_per_uint": float(scale_mm_per_uint),
        "window": {"x0": int(x0), "x1": int(x1), "y0": int(y0), "y1": int(y1)},
        "center_lonlat": [float(CENTER_LON), float(CENTER_LAT)],
        "bbox_lonlat": [float(lon_min), float(lat_min), float(lon_max), float(lat_max)],
        "times": times
    }
    with open(os.path.join(OUT_DIR, "metadata.json"), "w") as f:
        json.dump(meta, f, indent=2)

    for t in tqdm(range(T), desc="Writing PNG16"):
        u16 = np.clip(np.round(data[t] / scale_mm_per_uint), 0, 65535).astype(np.uint16)
        iio.imwrite(os.path.join(OUT_DIR, f"sfh_{t:03d}.png"), u16)

    print(f"Done. Export to: {OUT_DIR}")

if __name__ == "__main__":
    main()


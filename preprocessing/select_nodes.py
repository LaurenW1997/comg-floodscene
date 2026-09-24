#!/usr/bin/env python3
"""Node selection script (Section 3.4, first step, Eq. 1).

Takes the coordinates of the target area (Lat0, Lon0) and two half-widths in meters
(Dx zonal, Dy meridional), converts them to angular offsets

    dphi    = Dy / R_earth
    dlambda = Dx / (R_earth * cos(Lat0))

and selects every node of the model grid whose coordinates fall within
Lat0 +/- dphi and Lon0 +/- dlambda. The grid index bounds (y_min, y_max, x_min, x_max)
are the extreme indices of those nodes. Every node in that index range is listed with
its land-sea mask and terrain elevation; the export script requires them all to be
land cells.

Usage (on the model server):
    python select_nodes.py --grid /path/100m_MS_USACE_Verified.nc \
        --lat0 29.9548 --lon0 -90.0692 --dx 100 --dy 100 --out aoi_nodes.json

The script prints the selected window and the node nearest to (Lat0, Lon0). Use
--expect 2x2 to fail unless the window is exactly 2 by 2 nodes.
"""
import argparse, json, math, sys
import numpy as np

R_EARTH = 6371000.0
NY, NX = 2680, 5510   # rows (y, south to north) x columns (x, west to east) of the 100 m grid


def as_yx(arr, ny=NY, nx=NX):
    arr = np.squeeze(np.asarray(arr))
    if arr.shape == (ny, nx):
        return arr
    if arr.T.shape == (ny, nx):
        return arr.T
    raise SystemExit("grid array shape %s matches neither (%d,%d) nor its transpose" % (arr.shape, ny, nx))


def angular_offsets(lat0, dx_m, dy_m):
    """Eq. (1): half-widths in meters -> angular half-widths in degrees."""
    dphi = math.degrees(dy_m / R_EARTH)
    dlambda = math.degrees(dx_m / (R_EARTH * math.cos(math.radians(lat0))))
    return dphi, dlambda


def select_window(lat, lon, lat0, lon0, dphi, dlambda):
    """Index bounds of the nodes whose coordinates fall within the angular window."""
    inside = (np.abs(lat - lat0) <= dphi) & (np.abs(lon - lon0) <= dlambda)
    ys, xs = np.nonzero(inside)
    if ys.size == 0:
        raise SystemExit("no grid node falls within the window; enlarge --dx/--dy")
    return int(ys.min()), int(ys.max()), int(xs.min()), int(xs.max())


def nearest_node(lat, lon, lat0, lon0):
    d = (lat - lat0) ** 2 + (lon - lon0) ** 2
    y, x = np.unravel_index(int(np.argmin(d)), d.shape)
    return int(y), int(x)


def load_grid(path):
    import xarray as xr
    with xr.open_dataset(path) as g:
        lat = as_yx(g["lat_rho"].values); lon = as_yx(g["lon_rho"].values)
        mask = as_yx(g["mask_rho"].values); h = as_yx(g["h"].values)
        angle = as_yx(g["angle"].values) if "angle" in g.variables else None
    return lat, lon, mask, h, angle


def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--grid", required=True, help="model grid file with lat_rho, lon_rho, mask_rho, h")
    p.add_argument("--lat0", type=float, required=True); p.add_argument("--lon0", type=float, required=True)
    p.add_argument("--dx", type=float, required=True, help="zonal half-width, m")
    p.add_argument("--dy", type=float, required=True, help="meridional half-width, m")
    p.add_argument("--out", default="aoi_nodes.json")
    p.add_argument("--expect", default=None, help="e.g. 2x2: fail unless the window has this many rows x columns")
    a = p.parse_args(argv)

    lat, lon, mask, h, angle = load_grid(a.grid)
    dphi, dlambda = angular_offsets(a.lat0, a.dx, a.dy)
    y0, y1, x0, x1 = select_window(lat, lon, a.lat0, a.lon0, dphi, dlambda)
    ny_, nx_ = y1 - y0 + 1, x1 - x0 + 1
    yn, xn = nearest_node(lat, lon, a.lat0, a.lon0)
    print("Lat0=%.6f Lon0=%.6f  Dx=%.0f m Dy=%.0f m  ->  dphi=%.6f deg  dlambda=%.6f deg" % (a.lat0, a.lon0, a.dx, a.dy, dphi, dlambda))
    print("window: y %d..%d (%d rows), x %d..%d (%d columns); nearest node y=%d x=%d" % (y0, y1, ny_, x0, x1, nx_, yn, xn))
    nodes = []
    for y in range(y0, y1 + 1):
        for x in range(x0, x1 + 1):
            nodes.append({"y": y, "x": x, "lat": float(lat[y, x]), "lon": float(lon[y, x]),
                          "mask": int(mask[y, x]), "land_elevation_m": -float(h[y, x]),
                          "grid_angle_deg": (float(np.degrees(angle[y, x])) if angle is not None else None)})
            n = nodes[-1]
            print("  (y=%d, x=%d)  lat=%.6f lon=%.6f  mask=%d  land elev=%+.3f m%s"
                  % (y, x, n["lat"], n["lon"], n["mask"], n["land_elevation_m"], "  <- nearest" if (y, x) == (yn, xn) else ""))
    if a.expect:
        er, ec = (int(v) for v in a.expect.lower().split("x"))
        if (ny_, nx_) != (er, ec):
            sys.exit("window is %dx%d, expected %s; adjust --lat0/--lon0/--dx/--dy" % (ny_, nx_, a.expect))
    out = {"lat0": a.lat0, "lon0": a.lon0, "dx_m": a.dx, "dy_m": a.dy, "dphi_deg": dphi, "dlambda_deg": dlambda,
           "y_min": y0, "y_max": y1, "x_min": x0, "x_max": x1, "nearest": {"y": yn, "x": xn},
           "grid": a.grid, "nodes": nodes}
    with open(a.out, "w") as f:
        json.dump(out, f, indent=2)
    print("wrote", a.out)


if __name__ == "__main__":
    main()

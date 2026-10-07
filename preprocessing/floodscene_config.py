"""Shared loader for the FloodScene configuration file (Section 3.5).

The same JSON file is read by the preprocessing scripts here and by the Unity
application (FloodSceneConfig.cs). Paths in it are those of the model server.
"""
import json, math, os

R_EARTH = 6371000.0
REQUIRED = ("location_id", "target", "aoi", "model", "window", "experiments", "export", "scene")


def load_config(path):
    with open(path) as f:
        cfg = json.load(f)
    if cfg.get("schema") != "floodscene-config-1":
        raise SystemExit("%s: schema must be floodscene-config-1" % path)
    missing = [k for k in REQUIRED if k not in cfg]
    if missing:
        raise SystemExit("%s: missing sections %s" % (path, missing))
    a = cfg["aoi"]
    if int(a["rows"]) < 2 or int(a["cols"]) < 2:
        raise SystemExit("aoi.rows and aoi.cols must both be at least 2")
    cfg["_path"] = os.path.abspath(path)
    return cfg


def hydrograph_name(cfg, exp_name):
    return cfg["export"]["hydrograph_file"].format(name=exp_name, location_id=cfg["location_id"])


def forcing_name(cfg):
    return cfg["export"]["forcing_file"].format(location_id=cfg["location_id"])


def enu(lat, lon, lat0, lon0):
    """Local east-north offsets in metres of (lat, lon) from (lat0, lon0)."""
    e = math.radians(lon - lon0) * R_EARTH * math.cos(math.radians(lat0))
    n = math.radians(lat - lat0) * R_EARTH
    return e, n


def scene_xz(cfg, lat, lon):
    """Scene coordinates (x, z) of a point, by the transform of the scene section: ENU about the
    origin, rotated by rotation_deg about the vertical axis, scaled and shifted."""
    s = cfg["scene"]
    e, n = enu(lat, lon, s["origin_lat"], s["origin_lon"])
    th = math.radians(s.get("rotation_deg", 0.0))
    k = s.get("scale", 1.0)
    x = k * (math.cos(th) * e - math.sin(th) * n) + s["origin_xz"][0]
    z = k * (math.sin(th) * e + math.cos(th) * n) + s["origin_xz"][1]
    return x, z

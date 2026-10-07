#!/usr/bin/env python3
"""Compare a fresh export with the files deposited in data/ (same configuration).

    python verify_products.py --config ../config/new_orleans_french_quarter.json --fresh exported --deposited ../data

Reports the largest difference per hydrograph and per forcing series, and whether the
node list agrees.
"""
import argparse, json, os
import numpy as np
import pandas as pd
from floodscene_config import load_config, hydrograph_name, forcing_name


def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--config", required=True); p.add_argument("--fresh", required=True); p.add_argument("--deposited", required=True)
    a = p.parse_args(argv)
    cfg = load_config(a.config)
    ok = True
    for exp in cfg["experiments"]:
        name = hydrograph_name(cfg, exp["name"])
        f = pd.read_csv(os.path.join(a.fresh, name), index_col=0)
        d = pd.read_csv(os.path.join(a.deposited, "hydrographs", name), index_col=0)
        same_cols = list(f.columns) == list(d.columns)
        diff = float(np.abs(f.values - d.values).max()) if f.shape == d.shape else float("nan")
        print("%s: columns %s, shape %s vs %s, max |diff| = %s mm" % (name, "same" if same_cols else "DIFFER", f.shape, d.shape, diff))
        ok &= same_cols and f.shape == d.shape and diff <= 10 ** (-cfg["export"]["depth_decimals"])
    fn = forcing_name(cfg)
    f = json.load(open(os.path.join(a.fresh, fn))); d = json.load(open(os.path.join(a.deposited, "forcing", fn)))
    for key in ("rain_mm_h", "wind_speed_mps", "wind_dir_deg"):
        x, y = np.array(f[key]), np.array(d[key])
        diff = float(np.abs(x - y).max()) if x.shape == y.shape else float("nan")
        print("%s: n = %d vs %d, max |diff| = %.3f" % (key, x.size, y.size, diff))
        ok &= x.shape == y.shape and diff < 1e-3
    fn_nodes = [(n["y"], n["x"]) for n in f["nodes"]]; dn_nodes = [(n["y"], n["x"]) for n in d["nodes"]]
    print("nodes:", "same" if fn_nodes == dn_nodes else "DIFFER", fn_nodes, dn_nodes)
    ok &= fn_nodes == dn_nodes
    print("RESULT:", "match" if ok else "MISMATCH")
    raise SystemExit(0 if ok else 1)


if __name__ == "__main__":
    main()

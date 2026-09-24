#!/usr/bin/env python3
"""Compare a fresh export with the files deposited in this repository.

    python verify_products.py --new exported --ref ../data

Checks, per experiment, that the CSV time axis and every depth agree to 1e-6 mm, and that
the JSON time axis and the rainfall and wind series at the target location agree to 1e-9.
"""
import argparse, json, os, sys
import numpy as np, pandas as pd


def main(argv=None):
    p = argparse.ArgumentParser(); p.add_argument("--new", required=True); p.add_argument("--ref", required=True)
    p.add_argument("--location-id", default="new_orleans_french_quarter")
    a = p.parse_args(argv); ok = True
    for e in ("Exp1", "Exp2", "Exp3", "Exp4"):
        fn = "%s_sfcheadsubrt_4pts.csv" % e
        n = pd.read_csv(os.path.join(a.new, fn), index_col=0); r = pd.read_csv(os.path.join(a.ref, "hydrographs", fn), index_col=0)
        same = list(n.index) == list(r.index) and list(n.columns) == list(r.columns) and np.allclose(n.values, r.values, atol=1e-6)
        print("%s  %s" % (fn, "PASS" if same else "FAIL")); ok &= same
        if not same and n.shape == r.shape:
            print("   max abs diff %.6f mm" % np.abs(n.values - r.values).max())
    n = json.load(open(os.path.join(a.new, "ida_sites_all.json"))); r = json.load(open(os.path.join(a.ref, "forcing", "ida_sites_all.json")))
    ns = next(s for s in n["sites"] if s["id"] == a.location_id); rs = next(s for s in r["sites"] if s["id"] == a.location_id)
    same_t = n["time_utc"] == r["time_utc"]; print("JSON time axis  %s" % ("PASS" if same_t else "FAIL")); ok &= same_t
    for k in ("rain_mm_h", "wind_speed_mps", "wind_dir_deg"):
        same = np.allclose(ns[k], rs[k], atol=1e-9); print("JSON %-16s %s" % (k, "PASS" if same else "FAIL")); ok &= same
        if not same: print("   max abs diff %.6g" % np.abs(np.array(ns[k]) - np.array(rs[k])).max())
    print("ALL PASS" if ok else "DIFFERENCES FOUND"); sys.exit(0 if ok else 1)


if __name__ == "__main__":
    main()

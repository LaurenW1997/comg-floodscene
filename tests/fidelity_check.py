#!/usr/bin/env python3
"""Fidelity test (Section 5.1): the rendered water height at the anchor nodes equals the exported value.

FidelityCheck.cs, run in the Unity editor (F10 in Play mode), freezes the scene at every
integer hour of every experiment, samples the height of the water surface mesh at each
node and writes one CSV per experiment:

    hour,node,csv_mm,scene_mm,diff_mm

This script reads those files, checks the csv_mm column against the deposited hydrographs,
and reports the largest and root-mean-square deviation. It exits non-zero if the largest
deviation exceeds the tolerance.

    python tests/fidelity_check.py --logs <dir with fidelity_Exp*.csv> --data data/hydrographs --tolerance-mm 0.1
"""
import argparse, glob, math, os, sys
import pandas as pd


def main(argv=None):
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--logs", required=True); p.add_argument("--data", default="data/hydrographs")
    p.add_argument("--tolerance-mm", type=float, default=0.1)
    a = p.parse_args(argv)
    files = sorted(glob.glob(os.path.join(a.logs, "fidelity_Exp*.csv")))
    if not files:
        sys.exit("no fidelity_Exp*.csv in " + a.logs)
    worst, sq, n = 0.0, 0.0, 0
    for f in files:
        exp = os.path.basename(f)[len("fidelity_"):-4]
        log = pd.read_csv(f)
        hyd = pd.read_csv(os.path.join(a.data, exp + "_hydrographs.csv"), index_col=0)
        for _, r in log.iterrows():
            expected = float(hyd.iloc[int(r.hour), int(r.node)])
            if abs(expected - r.csv_mm) > 1e-6:
                sys.exit("%s hour %d node %d: logged csv value %.3f differs from the deposited file %.3f" % (exp, r.hour, r.node, r.csv_mm, expected))
        d = (log.scene_mm - log.csv_mm).abs()
        print("%s: %d samples, max |diff| = %.4f mm, rms = %.4f mm, depth up to %.1f mm"
              % (exp, len(log), d.max(), math.sqrt((d ** 2).mean()), log.csv_mm.max()))
        worst = max(worst, float(d.max())); sq += float((d ** 2).sum()); n += len(log)
    print("all: max |diff| = %.4f mm, rms = %.4f mm over %d samples" % (worst, math.sqrt(sq / n), n))
    sys.exit(0 if worst <= a.tolerance_mm else 1)


if __name__ == "__main__":
    main()

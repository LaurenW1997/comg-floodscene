# Reproducing the exported files on comsrv6

Paths are those recorded in the deposited metadata. Run from this directory.

```bash
GRID=/home/ywan245/result_analysis/grid/levee-ed/100m_MS_USACE_Verified.nc
BASE=/home/ywan245/result_analysis/nonlinear
FORCING=/home/ywan245/HRRR/forcing_HRRR_FINAL    # must hold the full-month rain_20210801_20210930.nc and UVwind_20210801_20210930.nc

# step 1: node selection (Eq. 1). Try the block centre first; --expect 2x2 fails if the window is not 2 by 2.
python select_nodes.py --grid $GRID --lat0 29.9554 --lon0 -90.0691 --dx 80 --dy 80 --out aoi_nodes.json --expect 2x2   # verified 2026-09-24

# steps 2 to 4: hydrographs, forcing series, metadata
python export_products.py --nodes aoi_nodes.json \
  --run Exp1=$BASE/0302_HOT_Mississippi_combine_USACE_Verified_Manning_0.028 \
  --run Exp2=$BASE/Exp2_nowind --run Exp3=$BASE/Exp3_norain --run Exp4=$BASE/Exp4_riveronly \
  --forcing-dir $FORCING --start 2021-08-29T00:00 --end 2021-09-02T00:00 --out exported

# compare with the deposited files
python verify_products.py --new exported --ref ../data
```

Expected: `select_nodes.py` prints the window y 1345..1346, x 3891..3892 with four land nodes, and
`verify_products.py` prints PASS for the four CSV files, the JSON time axis and the rainfall series; the wind series is expected to FAIL against the deposited JSON (see the provenance note in the README: the deposited wind was extracted from an earlier copy of the HRRR wind file). If the paper's intersection coordinates (29.9548, -90.0692) are
used as Lat0/Lon0 instead, a symmetric window of 100 m selects rows 1344 and 1345, one row south of
the deposited nodes; report the printed window either way.

# Reproducing the exported files on comsrv6

All paths are in `config/new_orleans_french_quarter.json` (grid, run directories, HRRR forcing files).
Run from this directory.

```bash
CFG=../config/new_orleans_french_quarter.json

# Section 3.3: node selection. Prints the nearest node, the chosen block and every node's mask and terrain.
python select_nodes.py --config $CFG --out aoi_nodes.json

# Section 3.4: hydrographs (0.1 mm) and the forcing JSON with the node metadata
python export_products.py --config $CFG --nodes aoi_nodes.json --out exported

# compare with the deposited files
python verify_products.py --config $CFG --fresh exported --deposited ../data

# the full-record Exp1 hydrograph quoted in Section 5 (265 rows)
python export_products.py --config $CFG --nodes aoi_nodes.json --out exported_full \
    --start 2021-08-25T00:00 --end 2021-09-05T00:00 --suffix _full_record
```

Expected: `select_nodes.py` reports the nearest node y=1345 x=3891 and the 2x2 block y 1345..1346,
x 3891..3892 (centroid about 2 m from the target), all four land cells. `verify_products.py` reports
a match for the four hydrographs, the node list and the rainfall series; the wind series is expected
to differ from the deposited JSON by up to 5 m/s (see the provenance note in the README).

#!/usr/bin/env python3
"""Cut the site forcing JSON to the 96 h render window (97 hourly rows) so that its rows
align 1:1 with the anchor-node hydrographs written by export_unity_4pts.py.

Input : the full-record JSON written on the model server (one entry per hour over the whole
        hindcast, here 265 steps from 2021-08-25 00:00 to 2021-09-05 23:00 UTC).
Output: the same structure with time_utc and every per-hour series of every site cut to
        [START, END] inclusive, plus a note in the metadata.

    python slice_forcing_window.py ida_sites_all_full.json ida_sites_all.json
"""
import json, sys
from datetime import datetime, timezone

START = datetime(2021, 8, 29, 0, 0, tzinfo=timezone.utc)
END = datetime(2021, 9, 2, 0, 0, tzinfo=timezone.utc)

src, dst = sys.argv[1], sys.argv[2]
d = json.load(open(src))
t = d['time_utc']
keep = [k for k, ts in enumerate(t) if START.timestamp() <= ts <= END.timestamp()]
assert keep == list(range(keep[0], keep[-1] + 1)) and len(keep) == 97, len(keep)
lo, hi = keep[0], keep[-1] + 1
d['time_utc'] = t[lo:hi]
for site in d['sites']:
    for key, val in site.items():
        if isinstance(val, list) and len(val) == len(t):
            site[key] = val[lo:hi]
d['metadata']['time_window'] = {'start_utc': START.isoformat(), 'end_utc': END.isoformat()}
d['metadata']['note'] = ('sliced to the 96 h render window; rows align 1:1 with '
                         'Exp*_sfcheadsubrt_4pts.csv. Full 265-step file kept in Chapter3/scripts/.')
json.dump(d, open(dst, 'w'), separators=(',', ':'))
print('wrote', dst, len(d['time_utc']), 'rows')

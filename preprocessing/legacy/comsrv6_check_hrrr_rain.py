#!/usr/bin/env python3
"""Check the HRRR precipitation at the target area against the series used in Unity (ida_sites_all.json).
Run on comsrv6:   python3 comsrv6_check_hrrr_rain.py [rain_file.nc]
Default file: /home/ywan245/HRRR/forcing_HRRR_FINAL/rain_20210801_20210930.nc (covers the whole 97 h window).
The 73-step subset rain_20210828_20210831.nc also works but stops at 31 Aug.
Needs numpy + netCDF4 (or xarray). Writes hrrr_rain_check.csv and, if matplotlib is present, hrrr_rain_check.png.
"""
import sys, datetime as dt, numpy as np
try:
    from netCDF4 import Dataset
except ImportError:
    Dataset=None
FN = sys.argv[1] if len(sys.argv)>1 else '/home/ywan245/HRRR/forcing_HRRR_FINAL/rain_20210801_20210930.nc'
# four anchor nodes (from CSVParser.cs) and the target centre
NODES = {'SW y1345_x3891':(29.954933,-90.069618),'SE y1345_x3892':(29.954933,-90.068581),
         'NW y1346_x3891':(29.955833,-90.069618),'NE y1346_x3892':(29.955833,-90.068581)}
CENTRE = (29.9548, -90.0692)
JSON_SITE = (29.96, -90.06)   # the (rounded) coordinate stored in ida_sites_all.json
T0 = dt.datetime(2021,8,29,0,0); NSTEP = 97          # rendered window, hourly
JSON_RAIN_MM_H = [0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.36, 0.72, 0.0, 0.0, 0.0, 0.0, 0.0, 2.88, 18.36, 5.4, 6.84, 7.92, 2.88, 15.48, 5.76, 0.36, 34.56, 11.16, 3.6, 4.32, 1.44, 1.8, 18.0, 0.0, 0.0, 23.04, 0.0, 0.0, 0.0, 0.72, 0.0, 6.12, 0.0, 0.0, 0.0, 0.0, 38.88, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0]   # the 97 values Unity uses (ida_sites_all.json, site new_orleans_french_quarter)
MJD0 = dt.datetime(1858,11,17)

def load(fn):
    if Dataset is not None:
        nc=Dataset(fn); lat=nc['lat'][:]; lon=nc['lon'][:]; tt=nc['rain_time'][:]; rain=nc['rain']
        return lat,lon,tt,rain,None
    import xarray as xr
    ds=xr.open_dataset(fn); return ds['lat'].values,ds['lon'].values,ds['rain_time'].values,ds['rain'],ds

lat,lon,tt,rain,ds=load(FN)
times=[MJD0+dt.timedelta(days=float(v)) for v in np.asarray(tt)]
print('file:',FN); print('grid:',lat.shape,'| steps:',len(times),'|',times[0],'->',times[-1],'| dt(h):',round((times[1]-times[0]).total_seconds()/3600,3))
# nearest cell for each node and the centre
def nearest(la,lo):
    d2=(lat-la)**2+((lon-lo)*np.cos(np.deg2rad(la)))**2; j,i=np.unravel_index(np.argmin(d2),d2.shape); return int(j),int(i)
cells={k:nearest(*v) for k,v in NODES.items()}; jc,ic=nearest(*CENTRE); jj,ij=nearest(*JSON_SITE)
print('JSON site cell (j,i):',(jj,ij),'-> SAME cell as centre' if (jj,ij)==(jc,ic) else '-> DIFFERENT cell from the centre: the JSON may have been extracted 1 km away')
print('centre cell (j,i):',(jc,ic),'at lat/lon',round(float(lat[jc,ic]),4),round(float(lon[jc,ic]),4))
for k,(j,i) in cells.items(): print('  node',k,'-> cell',(j,i),'same as centre' if (j,i)==(jc,ic) else 'DIFFERENT cell')
# time index of the window
idx=[]; 
for n in range(NSTEP):
    want=T0+dt.timedelta(hours=n); k=int(np.argmin([abs((t-want).total_seconds()) for t in times]))
    idx.append(k if abs((times[k]-want).total_seconds())<1800 else -1)
missing=sum(1 for k in idx if k<0); print('window steps found:',NSTEP-missing,'of',NSTEP,('(file ends before 2 Sep, use the monthly file)' if missing else ''))
def series(j,i):
    out=[]
    for k in idx:
        if k<0: out.append(np.nan); continue
        v=float(np.asarray(rain[k,j,i])); out.append(np.nan if (not np.isfinite(v) or v>1e30) else v*3600.0)
    return np.array(out)
hrrr=series(jc,ic); hrrr_js=series(jj,ij)
# 3x3 and 5x5 neighbourhood totals over the wet period, to see whether the block sits under the rain maximum
def block_total(j0,i0,r):
    tot=np.zeros((2*r+1,2*r+1))
    for a,j in enumerate(range(j0-r,j0+r+1)):
        for b,i in enumerate(range(i0-r,i0+r+1)):
            s=series(j,i); tot[a,b]=np.nansum(s)
    return tot
print('\n== hourly comparison (mm/h): step | time | HRRR cell | JSON | diff')
js=np.array(JSON_RAIN_MM_H,dtype=float)
for n in range(NSTEP):
    flag='' if (np.isnan(hrrr[n]) or abs(hrrr[n]-js[n])<0.05) else '  <<<'
    if js[n]>0.5 or (not np.isnan(hrrr[n]) and hrrr[n]>0.5) or flag:
        print(f'{n:3d} | {(T0+dt.timedelta(hours=n)):%d %b %H:%M} | {hrrr[n]:7.2f} | {js[n]:7.2f} | {hrrr[n]-js[n]:+6.2f}{flag}')
print('\nTOTAL over window  HRRR centre cell: %.1f mm   HRRR cell at JSON coord: %.1f mm   JSON: %.1f mm' % (np.nansum(hrrr), np.nansum(hrrr_js), js.sum()))
print('max abs diff JSON vs HRRR cell at JSON coord: %.2f mm/h' % np.nanmax(np.abs(hrrr_js-js)))
print('max hour           HRRR: %.1f at step %d   JSON: %.1f at step %d' % (np.nanmax(hrrr), int(np.nanargmax(hrrr)), js.max(), int(js.argmax())))
print('max abs difference: %.2f mm/h at step %d' % (np.nanmax(np.abs(hrrr-js)), int(np.nanargmax(np.abs(hrrr-js)))))
print('\n== lag test: correlation of JSON with HRRR shifted by k hours (k>0 means JSON lags HRRR)')
for k in (-2,-1,0,1,2):
    a=hrrr[max(0,k):NSTEP+min(0,k)]; b=js[max(0,-k):NSTEP+min(0,-k)]; m=~np.isnan(a)
    print(f'  k={k:+d}: r = {np.corrcoef(a[m],b[m])[0,1]:.3f}')
print('\n== 5x5 neighbourhood (3 km cells) window totals in mm, centre cell in the middle:')
tot=block_total(jc,ic,2)
for row in tot: print('   '+' '.join(f'{v:6.0f}' for v in row))
np.savetxt('hrrr_rain_check.csv',np.column_stack([np.arange(NSTEP),hrrr,hrrr_js,js]),delimiter=',',header='step,hrrr_centre_mm_h,hrrr_at_json_coord_mm_h,json_mm_h',comments='',fmt='%.3f')
print('\nwrote hrrr_rain_check.csv')
try:
    import matplotlib; matplotlib.use('Agg'); import matplotlib.pyplot as plt
    fig,ax=plt.subplots(figsize=(11,3.5)); x=np.arange(NSTEP)
    ax.bar(x-0.2,hrrr,width=0.4,label='HRRR forcing file'); ax.bar(x+0.2,js,width=0.4,label='JSON used in Unity')
    ax.set_xlabel('hour from 29 Aug 00 UTC'); ax.set_ylabel('mm/h'); ax.legend(); fig.tight_layout(); fig.savefig('hrrr_rain_check.png',dpi=150); print('wrote hrrr_rain_check.png')
except Exception as e: print('no plot:',e)

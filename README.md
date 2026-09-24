# Ida headset pipeline

Preprocessing scripts, Unity runtime scripts and exported products for the paper on delivering the output of a coupled ROMS and WRF-Hydro hindcast of Hurricane Ida (2021) to standalone headsets (Apple Vision Pro and Meta Quest 2). The repository holds the data path described in Sections 3 and 4 of the paper and the products that drive the four forcing scenarios of Section 5. It does not hold the full Unity project, because the commercial city model and the third-party rain, water and sky assets cannot be redistributed.

## Layout

```
preprocessing/   Python scripts that reduce the model output to the headset products (run on the model server)
unity/Scripts/   C# runtime scripts (copy into Assets/Scripts of a Unity 6 project)
unity/Editor/    C# editor utilities (copy into Assets/Editor)
unity/Shaders/   Street surface Shader Graph and water shader
unity/manifest.json, unity/ProjectVersion.txt   package versions and editor version of the original project
data/hydrographs/  Exp1 to Exp4 ponded depth at the four anchor nodes, 97 hourly rows, millimetres
data/forcing/      HRRR wind and rainfall at the target area, same 97 hours, JSON
data/stations/     station tables behind Tables 3 and 4 of the paper
```

## Preprocessing

The scripts read the hindcast output on the model server and write the products that the runtime consumes. Paths at the top of each script point at the server directories used for the paper and have to be changed for another installation.

- `extract_sfh_bbox.py` is the node selection step of Section 3.4. It takes the coordinate of the target area and two metric half-widths, converts them to grid index bounds, and cuts the area of interest out of the hourly output.
- `export_unity_4pts.py` is the hydrograph export. It reads the merged ponded depth field of each experiment at four fixed anchor nodes, checks that they are land cells, cuts the 96 hour window from 00:00 UTC 29 August to 00:00 UTC 2 September 2021, and writes one CSV per experiment plus `metadata.json` with the node indices and coordinates.
- `comsrv6_check_hrrr_rain.py` compares the rainfall series in the forcing JSON with the HRRR forcing file hour by hour.

- `extract_four_runs.py` reads the same merged fields of the four experiments at the thirteen validation stations and at the anchor nodes and writes the station tables in `data/stations/` (peak level, peak timing and increment relative to Exp4 per station and at the target area).
- `extract_ida_sites_all.py` is the forcing export (third and fourth steps of Section 3.4). At each site it takes the nearest ROMS grid point, reads the hourly free surface elevation and the HRRR rainfall rate and 10 m wind components, converts the wind to speed and the direction it blows towards (Eq. 2 and 3), and writes the full-record `ida_sites_all.json`.
- `slice_forcing_window.py` cuts that JSON to the same 97 hourly rows as the hydrographs, so that the runtime advances both from one step counter.

Requirements: Python 3 with numpy, pandas, xarray, netCDF4 and tqdm (matplotlib and imageio only for the optional check plots).

## Unity runtime

Developed in Unity 6 LTS (6000.2.8f1) with the Universal Render Pipeline. The Apple Vision Pro build uses PolySpatial 2.4.3 and the Meta Quest 2 build uses OpenXR. `unity/manifest.json` lists the package versions.

Runtime scripts, in the order of the data path:

- `CSVParser.cs` and `FloodAnchorData.cs` read a hydrograph CSV into per-node time series in metres.
- `FloodLevelMover.cs` moves the flat water plane to the mean of the four nodal depths (Eq. 4) and owns the step counter that every other script follows. `loopDurationMinutes` sets how long the 96 hour window takes to play. `freeze` and `freezeStep` hold the scene at one hour for captures.
- `FloodTextureController.cs` and `FloodDataToTexture.cs` synthesize the wetness mask on the street surface from the four nodal depths by inverse distance weighting (Eq. 5 and 6) and write it to the material each step.
- `SpatialFloodVisualizer.cs` is an earlier per-vertex displacement of the water mesh from the same weights, kept for reference.
- `HurricaneRainDriver.cs` reads `ida_sites_all.json`, selects the site by `siteId`, and sets the rain particle emission rate from the rainfall rate, the drop drift from the wind vector and the surface agitation from the wind speed, in step with `FloodLevelMover`.
- `StormLightning.cs`, `StormAmbience.cs`, `SkyRotator.cs`, `SimpleStormCycle.cs` and `RainFollower.cs` are atmosphere and comfort helpers.
- `EditorFlyCam.cs` and `FigureCapture.cs` are editor-only helpers for moving the camera and capturing the figure panels.

`unity/Editor/StreetReliefReport.cs` reports the relief of the street surface inside the 100 m by 100 m area (used for the rigid-plane discussion in the paper). `MeshBaker.cs` bakes the rain rod mesh.

To use the scripts, create a Unity 6 URP project, add the packages in `manifest.json`, copy `unity/Scripts`, `unity/Editor` and `unity/Shaders` into `Assets`, put the files of `data/hydrographs` and `data/forcing` under `Assets/Flood Data`, and attach `FloodLevelMover`, `FloodTextureController` and `HurricaneRainDriver` to the water plane, the street surface and the rain emitter of your own scene. The scripts drive any street geometry that carries the `Road_Ida` material.

## Data

- `data/hydrographs/ExpN_sfcheadsubrt_4pts.csv`: time (UTC) and ponded depth in mm at nodes (y, x) = (1345, 3891), (1345, 3892), (1346, 3891), (1346, 3892) of the 100 m WRF-Hydro routing grid. Exp1 full forcing, Exp2 wind removed, Exp3 precipitation removed, Exp4 both removed.
- `data/forcing/ida_sites_all.json`: hourly wind speed, wind direction (direction the wind blows towards), rainfall rate and free surface elevation at the site `new_orleans_french_quarter` over the same 97 hours. The Exp2 to Exp4 forcing is the Exp1 series with the removed component set to zero.
- `data/stations/table4_stations.csv`: peak water level and its time at the thirteen validation stations for the four experiments. `table5_targetblock.csv`: peak mean depth at the target area. `aoi_topography.csv`: terrain height of the four anchor nodes. `targetblock_timeseries.csv`: hourly mean depth and elevation at the target area over the full record.

The full hindcast output is held at LSU and can be regenerated with the GAm-CHFS configuration of Zhao et al. (2026).

## Not included

The photogrammetric city model (Reversed Interactive, 2023), the SUIMONO water system, the RainMaker and FullOpaqueRain particle assets, the Bitgem, MOOD WARE and SkySeries assets, and the Unity scene that assembles them are commercial or third-party and are not redistributed.

## License

MIT, see `LICENSE`.

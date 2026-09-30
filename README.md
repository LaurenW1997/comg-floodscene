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

Two scripts, run on the model server, reduce the hindcast to the exported files. Paths at the top of `RUN_ON_COMSRV6.md` are the ones used for the paper.

- `select_nodes.py` is the node selection script (Section 3.4, first step). It takes the coordinates of the target area (Lat0, Lon0) and two half-widths in meters (Dx, Dy), converts them to angular offsets by Eq. (1), and writes `aoi_nodes.json` with the grid index bounds and every node in that window, its land-sea mask and its terrain elevation.
- `export_products.py` is the export script (steps 2 to 4). It checks that every selected node is a land cell, cuts the hourly output of each experiment to the 96 hour window, and writes one CSV hydrograph per experiment (ponded depth in mm at each node), the JSON forcing file (hourly wind speed, wind direction toward which the wind blows, and rainfall rate at the target area from the HRRR files, Eq. 2 and 3) and `metadata.json`.
- `verify_products.py` compares a fresh export with the files deposited in `data/`.

Provenance of the deposited files (verified on the model server on 2026-09-24): `select_nodes.py` with Lat0 = 29.9554, Lon0 = -90.0691 and Dx = Dy = 80 m selects nodes (1345, 3891), (1345, 3892), (1346, 3891), (1346, 3892); `export_products.py` reproduces the four CSV hydrographs and the rainfall series of `ida_sites_all.json` exactly from the HRRR file `rain_20210801_20210930.nc`. The wind series of the deposited JSON was extracted in 2025 from an earlier copy of the HRRR wind file that no longer exists; a re-export from the current `UVwind_20210801_20210930.nc` gives the same pattern (correlation 0.93) with hourly differences of up to 5 m/s.

Requirements: Python 3 with numpy, pandas, xarray and netCDF4.

`legacy/` holds the scripts that produced the deposited files before the chain above was consolidated (`export_unity_4pts.py` with hard-coded nodes, `extract_ida_sites_all.py` and `slice_forcing_window.py` for the JSON, `extract_sfh_bbox.py` from an earlier area-of-interest search, and `comsrv6_check_hrrr_rain.py`). They are kept for provenance only.

## Unity runtime

Developed in Unity 6 LTS (6000.2.8f1) with the Universal Render Pipeline. The Apple Vision Pro build uses PolySpatial 2.4.3 and the Meta Quest 2 build uses OpenXR. `unity/manifest.json` lists the package versions.

Runtime scripts, in the order of the data path:

- `CSVParser.cs` and `FloodAnchorData.cs` read a hydrograph CSV into per-node time series in metres.
- `FloodLevelMover.cs` drives the water surface and owns the step counter that every other script follows. In the default `LevelPool` mode the surface is a mesh of 1 m cells over the 100 m square between the four node centers, and the height of each vertex above the street is the modeled water surface elevation minus the modeled terrain, interpolated bilinearly between the four nodes. At a wet node the depth equals the modeled ponded depth, at a dry node the surface lies below the street, and the waterline falls where the two meet. The terrain elevations of the four nodes are the `land_elevation_m` values of `data/hydrographs/metadata.json` (`nodeTerrainElevation`, or assign the file to `metadataJson`). `north` states which scene axis is grid north. A fixed perturbation of at most `edgeNoiseAmplitude` (2.5 cm), zero at the four nodes, stands in for the relief that a planar street asset lacks, so the waterline is not a straight line. The earlier `MeanPlane` mode, one flat plane at the mean of the four nodal depths, is kept for comparison. `loopDurationMinutes` sets how long the 96 hour window takes to play. `freeze` and `freezeStep` hold the scene at one hour for captures.
- `FloodTextureController.cs` writes the wetness mask of the street surface to the road material each step. In `LevelPool` mode it evaluates the same depth field as the water surface at every texel, located through the UV layout of the road mesh, so the wet-dry boundary of the street coincides with the waterline. In the experiments with rainfall the street also carries a base wetness (`dampBase`) that rises with the recent rainfall (`dampAfterRain`, `rainForFullDamp`, `dampHalfLifeHours`); without rainfall the street stays dry. The mask value is encoded so that the smoothness the `Road_Ida` shader derives from it equals the intended wetness. In `MeanPlane` mode the mask is the earlier inverse distance weighting of the four nodal depths. `FloodDataToTexture.cs` is an older variant that is not used in the scene.
- `SpatialFloodVisualizer.cs` is an earlier per-vertex displacement of the water mesh from the same weights, kept for reference.
- `HurricaneRainDriver.cs` reads `ida_sites_all.json`, selects the site by `siteId`, and sets the rain particle emission rate from the rainfall rate, the drop drift from the wind vector and the surface agitation from the wind speed, in step with `FloodLevelMover`.
- `ScenarioSwitcher.cs` lets the user cycle through the four experiments inside the headset: a controller button on the Meta Quest 2, or on the Apple Vision Pro a pinch while looking at a sign (any object with a collider assigned to `pinchTarget`, so that pinches elsewhere are ignored), or the space key in the editor. It re-parses the chosen CSV, keeps the playback at its current hour and sets the rain driver's scenario; the JSON forcing file is shared.
- `StormLightning.cs`, `StormAmbience.cs`, `SkyRotator.cs`, `SimpleStormCycle.cs` and `RainFollower.cs` are atmosphere and comfort helpers.
- `EditorFlyCam.cs` and `FigureCapture.cs` are editor-only helpers for moving the camera and capturing the figure panels.

`unity/Editor/StreetReliefReport.cs` reports the relief of the street surface inside the 100 m by 100 m area (used for the city-model discussion in Section 6.2 of the paper). `MeshBaker.cs` bakes the rain rod mesh. `ScenarioSignStyler.cs` (menu Chapter3, Restyle scenario sign) gives the in-scene sign that `ScenarioSwitcher` updates a rounded translucent panel and a two-line label at one font size for all four experiments.

To use the scripts, create a Unity 6 URP project, add the packages in `manifest.json`, copy `unity/Scripts`, `unity/Editor` and `unity/Shaders` into `Assets`, put the files of `data/hydrographs` and `data/forcing` under `Assets/Flood Data`, and attach `FloodLevelMover`, `FloodTextureController` and `HurricaneRainDriver` to the water plane, the street surface and the rain emitter of your own scene. The scripts drive any street geometry that carries the `Road_Ida` material.

## Data

- `data/hydrographs/ExpN_sfcheadsubrt_4pts.csv`: time (UTC) and ponded depth in mm at nodes (y, x) = (1345, 3891), (1345, 3892), (1346, 3891), (1346, 3892) of the 100 m WRF-Hydro routing grid. Exp1 full forcing, Exp2 wind removed, Exp3 precipitation removed, Exp4 both removed.
- `data/hydrographs/Exp1_full_record_4pts.csv`: the same four nodes for Exp1 over the full simulation record, 25 August 00:00 to 5 September 00:00 UTC (265 hourly rows), exported with `export_products.py --start 2021-08-25T00:00 --end 2021-09-05T00:00`; it is the source of the per-node depths quoted in Section 5.2.2 of the paper.
- `data/forcing/ida_sites_all.json`: hourly wind speed, wind direction (direction the wind blows towards), rainfall rate and free surface elevation at the site `new_orleans_french_quarter` over the same 97 hours. The Exp2 to Exp4 forcing is the Exp1 series with the removed component set to zero.
- `data/stations/table4_stations.csv`: peak water level and its time at the thirteen validation stations for the four experiments. `table5_targetblock.csv`: peak mean depth at the target area. `aoi_topography.csv`: terrain height of the four anchor nodes. `targetblock_timeseries.csv`: hourly mean depth and elevation at the target area over the full record.

The full hindcast output is held at LSU and can be regenerated with the GAm-CHFS configuration of Zhao et al. (2026).

## Not included

The photogrammetric city model (Reversed Interactive, 2023), the SUIMONO water system, the RainMaker and FullOpaqueRain particle assets, the Bitgem, MOOD WARE and SkySeries assets, and the Unity scene that assembles them are commercial or third-party and are not redistributed.

## License

MIT, see `LICENSE`.

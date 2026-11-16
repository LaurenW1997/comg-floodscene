# FloodScene

A configurable pipeline from coupled hydrological and ocean simulations to standalone headsets (Apple Vision Pro and Meta Quest 2): preprocessing scripts, Unity runtime scripts, the configuration file and the exported products of the Hurricane Ida (2021) case. The repository holds the data path described in Sections 3 and 4 of the paper and the products that drive the four forcing experiments of Section 5. It does not hold the full Unity project, because the commercial city model and the third-party rain, water and sky assets cannot be redistributed.

## Layout

```
config/            the configuration file (Section 3.5): one JSON read by the preprocessing and by the Unity application
preprocessing/     Python scripts that reduce the model output to the exported files (run on the model server)
tests/             fidelity test of Section 5.1 (reads the log written by FidelityCheck.cs)
unity/Scripts/     C# runtime scripts (copy into Assets/Scripts of a Unity 6 project)
unity/Editor/      C# editor utilities (copy into Assets/Editor)
unity/Shaders/     Street surface Shader Graph and water shader
unity/manifest.json, unity/ProjectVersion.txt   package versions and editor version of the original project
data/hydrographs/  Exp1 to Exp4 ponded depth at the anchor nodes, 97 hourly rows, 0.1 mm (per scenario)
data/forcing/      HRRR wind and rainfall at the target over the same 97 hours, with the node metadata (per location)
data/stations/     station tables behind the tables of Section 5
```

## Configuration

Everything that depends on the event, the location or the model grid is in one file, `config/new_orleans_french_quarter.json`: the target coordinates and the size of the block of anchor nodes (`aoi.rows` x `aoi.cols`), the names of the grid and output variables, the unit of the water level and the vertical datum, the forcing files and variables, the time window, the experiments with their run directories and their rain and wind flags, the names of the exported files, and the `scene` section that places the block in the Unity scene (origin, rotation, scale), sets the mask resolution, the playback length and the perturbation. The preprocessing scripts take it with `--config`; the Unity application loads the same file from `Resources/FloodScene/floodscene.json`.

## Preprocessing

Two scripts, run on the model server, reduce the hindcast to the exported files. `RUN_ON_COMSRV6.md` lists the commands used for the paper.

- `select_nodes.py --config <file>` is the node selection script (Section 3.3). It finds the grid node nearest to the target and chooses the rows x cols block of nodes whose centroid lies nearest to the target among the blocks containing that node, checks that every node is a land cell, and writes `aoi_nodes.json` (node indices, coordinates, terrain elevations).
- `export_products.py --config <file> --nodes aoi_nodes.json` is the export script (Section 3.4). For every experiment it cuts the hourly output to the window and writes one hydrograph CSV (ponded depth in mm to 0.1 mm, one column per node, in the node order of `aoi_nodes.json`), and it writes the forcing JSON: hourly wind speed, wind direction (toward which the wind blows) and rainfall rate at the target from the HRRR files, together with the node indices, coordinates and terrain elevations and the declaration of the quantity and the datum. These two kinds of file are all the application reads (Table 2 of the paper). An `export_log.json` records what was read.
- `verify_products.py` compares a fresh export with the files deposited in `data/`.
- `floodscene_config.py` is the shared loader of the configuration file.

Provenance of the deposited files: `select_nodes.py` with the configuration above selects nodes (1345, 3891), (1345, 3892), (1346, 3891), (1346, 3892) of the 100 m grid; `export_products.py` reproduces the four hydrographs and the rainfall series exactly from the HRRR file `rain_20210801_20210930.nc` (verified on the model server on 2026-09-24 with the previous file layout; the files in `data/` were converted to the present layout by `preprocessing/legacy/migrate_deposited_2026-10.py`, which only rounds the depths to 0.1 mm and folds the node metadata into the forcing JSON). The wind series of the deposited JSON was extracted in 2025 from an earlier copy of the HRRR wind file that no longer exists; a re-export from the current `UVwind_20210801_20210930.nc` gives the same pattern (correlation 0.93) with hourly differences of up to 5 m/s.

Requirements: Python 3 with numpy, pandas, xarray and netCDF4.

`legacy/` holds the scripts that produced the deposited files before the chain above was consolidated. They are kept for provenance only.

## Unity runtime

Developed in Unity 6.2 (editor 6000.2.8f1) with the Universal Render Pipeline. The Apple Vision Pro build uses PolySpatial 2.4.3 and the Meta Quest 2 build uses OpenXR. `unity/manifest.json` lists the package versions.

Runtime scripts, in the order of the data path:

- `FloodSceneConfig.cs` loads the configuration file and the forcing JSON from `Resources/FloodScene/` and places the block of anchor nodes in the scene by the transform of the configuration (local east-north offsets from the origin, rotated and scaled). Every other script reads the location, the nodes, the experiments and the scene settings from it. If the scene has no such component one is created at start.
- `CSVParser.cs` and `FloodAnchorData.cs` read a hydrograph CSV into per-node series in metres and check that its columns match the nodes of the forcing file, in order.
- `FloodLevelMover.cs` drives the water surface and owns the step counter that every other script follows. The surface is a mesh with `cellsPerSpacing` cells between neighbouring nodes (100, i.e. 1 m, for the 100 m grid). The height of a vertex above the street is the interpolated water surface elevation minus the interpolated terrain, Eqs. (1) and (2) of the paper: at a wet node the water surface elevation is terrain plus the exported depth, at a dry node it is the mean elevation of the wet nodes, so the surface there lies below the street and is hidden by it. The bilinear weights of every vertex are computed once when the mesh is built. A fixed perturbation (`perturbation_amplitude_m`, `perturbation_scale_m` of the configuration), zero at the nodes, stands in for the relief that a planar street asset lacks; a shore bias of at most `shoreBias` lowers the surface where it is shallower than 5 cm, also zero at the nodes. At a node the depth shown equals the exported value. The opacity of the water is written to the second UV channel of the mesh for the water shader to read: zero at the waterline, rising to one where the water is `opacityFadeDepth` (5 cm) deep. `freeze` and `freezeStep` hold the scene at one hour for captures; `loopDurationMinutes` comes from the configuration unless overridden.
- `FloodTextureController.cs` writes the wetness mask of the street surface to the road material each frame, at the resolution of the configuration. Each texel is located through the UV layout of the road mesh and evaluated on the same height field as the water surface, so the wet-dry boundary of the street coincides with the waterline. In the experiments with rainfall the street also carries a base wetness (`dampBase`) that rises with the recent rainfall (`dampAfterRain`, `rainForFullDamp`, `dampHalfLifeHours`); without rainfall the street stays dry. The mask value is encoded so that the smoothness the `Road_Ida` shader derives from it equals the intended wetness.
- `HurricaneRainDriver.cs` sets the rain particle emission rate from the rainfall rate, the drop drift from the wind vector and the surface agitation from the wind speed, in step with `FloodLevelMover`. The experiment index selects, from the configuration, whether the rain and the wind are present; the removed component is set to zero. The emission rate follows the square root of the rainfall rate and reaches `maxEmissionRate` (12300 drops per second) at `rainForMaxEmission` (25 mm/h), within a budget of `maxParticles` (8000) live drops set for the Apple Vision Pro, where PolySpatial bakes the particles to a mesh. With no rain the system emits a few drops of zero size, so that the baked mesh keeps refreshing. The surface agitation grows with the wind speed up to `refWindSpeed` (15 m/s) and does not fall below `calmWaveFactor` (0.4) of its maximum.
- `ScenarioSwitcher.cs` lets the user cycle through the experiments of the configuration inside the headset: a controller button on the Meta Quest 2, or on the Apple Vision Pro a pinch while looking at a sign (any object with a collider assigned to `pinchTarget`), or the space key in the editor. It loads the next hydrograph by name, keeps the playback at its current hour and switches the rain driver.
- `SceneInfoPanel.cs` rewrites the label of the scenario sign every frame with the experiment name, the model date and hour on display, the rainfall rate and wind speed of that hour (with the removed component zeroed), the modeled water depth at the user's position (Eq. 2 evaluated at the camera) and a fixed caption stating that the depth comes from a simulation without municipal drainage; with `followCamera` the sign stays in front of the user, for joystick locomotion on the Meta Quest 2.
- `FidelityCheck.cs` (F8 in Play mode in the editor; in a headset build another script can start `RunAll`) freezes the scene at every hour of every experiment, samples the water surface mesh at each node and writes `fidelity_<Exp>.csv`; `tests/fidelity_check.py` reads the files and reports the largest deviation from the exported values (Section 5.1). The logs of the run reported in the paper (8 October 2026, Unity 6000.2.8f1 editor: 1552 samples, largest and root-mean-square deviation below 1e-4 mm) are in `tests/fidelity_logs_2026-10-08/`. The same check on the Apple Vision Pro on 16 November 2026 returned identical files.
- `WaterSkyLight.cs` sets the brightness of the light on the water surface (`intensityExponent`, in stops, -2 by default). On the Apple Vision Pro it lights the water from the storm sky image of the scene and reduces the share of the room lighting, because RealityKit otherwise lights every object from the room the user is in. Under the Universal Render Pipeline (the editor and the Meta Quest 2) it applies the same factor to the color of the water. It is created at start and acts on the water Shader Graph of the full scene; the `FloodScene/Water` shader of the minimal demo scene carries the resulting color as its default.
- `StormAmbience.cs` sets the loudness of the rain loops from the rainfall rate and of the wind loop from the wind speed. `StormLightning.cs`, `SkyRotator.cs`, `SimpleStormCycle.cs` and `RainFollower.cs` are atmosphere and comfort helpers.
- `EditorFlyCam.cs` and `FigureCapture.cs` are editor-only helpers for moving the camera and capturing the figure panels.

`unity/Editor/FloodSceneDemoBuilder.cs` (menu Chapter3, Create minimal demo scene) builds a scene that runs the whole runtime without the commercial city model or any third-party asset: a 100 m street block with a crossing, curbs, sidewalks and block buildings made of primitives, the `Road_Ida` street material with procedurally generated textures, the water surface with `unity/Shaders/FloodSceneWater.shader`, a built-in rain particle system, the data manager, the scenario sign and a fly camera. It saves `Assets/FloodScene/MinimalScene.unity`; Play runs the Ida case, Space cycles the experiments, F9 captures the panels and F8 runs the fidelity check. The scene runs in the editor and builds for the desktop; it is not a visionOS scene (the water shader is a code shader, which passthrough does not allow). `unity/Editor/StreetReliefReport.cs` reports the relief of the street surface inside the block (used for the city-model discussion of the paper). `MeshBaker.cs` bakes the rain rod mesh. `ScenarioSignStyler.cs` (menu Chapter3, Create or restyle scenario sign) creates the in-scene sign if the scene has none, or restyles it: a rounded translucent panel, a TextMeshPro label sized for the five lines of `SceneInfoPanel`, the collider that `ScenarioSwitcher` uses as pinch target, and camera following where the scene has joystick locomotion.

To use the scripts, create a Unity 6 URP project, add the packages in `manifest.json`, copy `unity/Scripts`, `unity/Editor` and `unity/Shaders` into `Assets`, copy the configuration file to `Assets/Resources/FloodScene/floodscene.json` and the files of `data/hydrographs` and `data/forcing` into the same folder, and attach `FloodLevelMover`, `FloodTextureController` and `HurricaneRainDriver` to the water surface object, the street surface and the rain emitter of your own scene. The water surface object only needs a MeshFilter and a MeshRenderer with the water material; the mesh is built at start over the block of nodes placed by the configuration. The scripts drive any street geometry that carries the `Road_Ida` material. Retargeting to another location means a new configuration file, a new pair of exported files and a street geometry; another scenario at the same location means only a new hydrograph CSV.

## Data

- `data/hydrographs/ExpN_hydrographs.csv`: time (UTC) and ponded depth in mm (0.1 mm) at nodes (y, x) = (1345, 3891), (1345, 3892), (1346, 3891), (1346, 3892) of the 100 m WRF-Hydro routing grid, 97 hourly rows from 00:00 UTC 29 August to 00:00 UTC 2 September 2021. Exp1 full forcing, Exp2 wind removed, Exp3 precipitation removed, Exp4 both removed.
- `data/hydrographs/Exp1_full_record_hydrographs.csv`: the same four nodes for Exp1 over the full simulation record, 25 August 00:00 to 5 September 00:00 UTC (265 hourly rows); it is the source of the per-node depths quoted in Section 5 of the paper.
- `data/forcing/new_orleans_french_quarter_forcing.json`: hourly wind speed, wind direction (direction the wind blows toward) and rainfall rate at the target over the same 97 hours, the node indices, coordinates and terrain elevations (NAVD88), the declaration of the exported quantity, the window and the provenance. The Exp2 to Exp4 forcing is the Exp1 series with the removed component set to zero, which the application applies at runtime.
- `data/stations/table4_stations.csv`: peak water level and its time at the thirteen validation stations for the four experiments. `table5_targetblock.csv`: peak mean depth at the target area. `aoi_topography.csv`: terrain height of the four anchor nodes. `targetblock_timeseries.csv`: hourly mean depth and elevation at the target area over the full record.

The full hindcast output is held at LSU and can be regenerated with the GAm-CHFS configuration of Zhao et al. (2026).

## Not included

The photogrammetric city model (Reversed Interactive, 2023), the SUIMONO water system, the RainMaker and FullOpaqueRain particle assets, the Bitgem, MOOD WARE and SkySeries assets (the water Shader Graph of the full scene is a modified copy of a Bitgem graph), and the Unity scene that assembles them are commercial or third-party and are not redistributed.

## License

MIT, see `LICENSE`.

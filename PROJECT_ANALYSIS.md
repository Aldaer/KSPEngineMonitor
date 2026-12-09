# Engine Thrust Monitor - Project Analysis

## Overview

Engine Thrust Monitor is a Kerbal Space Program (KSP) 1.12.x flight-plugin that displays active engine thrust in a draggable in-game window. It also calculates thrust limiter settings intended to retain maximum thrust while keeping residual torque about the vessel center of mass near zero.

The repository contains:

- A .NET Framework 4.7.2 plugin assembly.
- KSP `GameData` assets.
- A standalone .NET 10 test project for the torque/force optimizer.

## Repository Layout

| Path | Purpose |
| --- | --- |
| `src/EngineThrustMonitor/EngineThrustMonitor.cs` | KSP plugin lifecycle, settings, UI, engine measurement, and limiter application. |
| `src/EngineThrustMonitor/ForceOptimizer.cs` | Standalone bounded linear-programming implementation for thrust rebalance calculations. |
| `src/EngineThrustMonitor/EngineThrustMonitor.csproj` | Plugin build configuration and KSP reference locations. |
| `GameData/EngineThrustMonitor/` | Installable mod files, including DLL, textures, version metadata, and settings. |
| `tests/Calctests/` | xUnit tests covering `ForceOptimizer` scenarios. |
| `README.md` | User-facing controls, settings, rebalance behavior, and build instructions. |

## Main Plugin Behavior

`EngineThrustWindow` is registered for the KSP flight scene with `[KSPAddon(KSPAddon.Startup.Flight, false)]`.

### Engine monitoring

The plugin refreshes engine data every 0.2 seconds and:

- Finds `ModuleEngines` instances on the active vessel.
- Includes engines that are enabled and ignited.
- Shows current thrust, rated maximum thrust, and flameout state.
- Renders a total row when more than one engine is active.
- Calculates percentage of rated maximum as current thrust divided by rated maximum thrust.
- Hides with the stock UI and exposes a stock application-launcher button plus `Alt+E`.

The window is redraw-to-fit, draggable by its title bar, and prevented from rotating or zooming the camera while the pointer is over it.

### Rebalancing

The **Rebalance Engines** action runs in `Update` rather than directly in IMGUI to keep the UI layout stable.

The rebalance process:

1. Reads the active vessel center of mass.
2. Excludes disabled, unignited, and flameout engines.
3. Computes each engine's available full-throttle force using its maximum thrust and current pressure Isp ratio.
4. Computes force application positions and torques about the vessel center of mass.
5. Assumes gimbal transforms are in their neutral pose.
6. Uses `ForceOptimizer` to find limiter coefficients between 0 and 1.
7. Applies accepted coefficients as thrust percentages.

The implementation protects against an absent torque-free solution and leaves existing limiters unchanged if the calculated thrust is effectively zero.

### Engine force model

`TryGetEngineForceAndTorque` handles engines with multiple thrust transforms and weighted thrust multipliers. The per-transform force direction is `-thrustTransform.forward` in the neutral pose, and torque is calculated as `r x F`, where `r` is the transform position relative to the vessel center of mass.

The atmospheric thrust model scales `maxThrust` by the engine atmosphere curve ratio at the current pressure. Jet-engine speed/altitude curves, aerodynamics, RCS, and reaction wheels are not included.

## Settings

Settings are loaded and saved from:

`GameData/EngineThrustMonitor/PluginData/settings.cfg`

The `EngineThrustMonitor` node contains:

| Key | Purpose | Default |
| --- | --- | --- |
| `opacity` | Window opacity, clamped to 0 through 1. | `0.6` |
| `x` | Initial window horizontal position. | `120` |
| `y` | Initial window vertical position. | `120` |
| `visible` | Whether the window starts visible. | `True` |
| `rebalanceInterval` | Seconds between automatic rebalances, with a minimum accepted value of `0.1`. | `3.0` |
| `autoRebalance` | Whether automatic rebalancing starts enabled. | `False` |
| `torqueToleranceFactor` | Allowed residual torque fraction based on total thrust and reference length. | `0.001` |
| `referenceLength` | Reference length, in meters, used in the tolerance calculation. | `1` |

The settings file is read at plugin start and saved when the flight plugin is destroyed. Position and visibility changes should therefore persist for the next flight-session lifecycle.

## Force Optimizer

`ForceOptimizer.MaxForceZeroTorque`:

- Maximizes thrust along an iteratively updated resultant-force direction.
- Limits each engine coefficient to `[0,1]`.
- Limits component-wise residual torque using a tolerance derived from:

  `torqueTolFactor * referenceLength * sum(engine force magnitudes)`

- Uses a small bounded simplex solver with 3 torque constraint rows.
- Stops after 20 re-linearization iterations or when it no longer improves total force.

The tests in `tests/Calctests/ForceOptimizerTests.cs` cover symmetric and asymmetric engine rings, multiple active-engine subsets, ideal geometry, and positions taken from an example KSP save.

## Build and Test

The plugin project targets `net472` and requires KSP's managed assemblies. The default `KSPDIR` is the Steam Kerbal Space Program installation path, but it can be overridden:

```sh
dotnet build src/EngineThrustMonitor/EngineThrustMonitor.csproj \
  -c Release \
  -p:KSPDIR="/path/to/Kerbal Space Program"
```

The build copies the resulting DLL into the repository `GameData/EngineThrustMonitor/Plugins` directory. In a Release build, it also copies settings and textures to an existing KSP installation.

Run optimizer tests with:

```sh
dotnet test tests/Calctests/Calctests.csproj
```

## Optimizer API

`MaxForceZeroTorque(P, F)` provides a compatibility overload that uses the plugin defaults:

- `torqueTolFactor = 0.001`
- `referenceLength = 1.0`

Callers that require custom tolerance settings can use `MaxForceZeroTorque(P, F, torqueTolFactor, referenceLength)`.

## Operational Notes

- Run rebalancing again after staging or substantial fuel burn changes the center of mass.
- A gimbal is modeled at neutral rather than at its live deflection.
- The model treats engines as continuous available force; it does not model jet speed/altitude performance.
- The test for a trivial solution rejects effectively zero thrust rather than applying all-zero limiters.

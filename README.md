# Engine Thrust Monitor (KSP 1.12.x)

A semi-transparent, draggable window listing every active engine on the current vessel,
with thrust in kN and as a percentage of the engine's rated max thrust.

## Controls
- **Stock toolbar button** (flight scene) or **Alt+E** – show/hide the window (the "x" in its corner also hides it)
- **Drag the title bar** – move it
- The window resizes automatically to fit its contents
- **Rebalance Engines** button – see below
- **Reset to 100%** button – sets every engine's thrust limiter back to 100%
- Hides automatically with the stock UI (F2)

## Rebalance Engines
Sets thrust limiters so the active engines give the most thrust possible with zero net torque about the
vessel's center of mass:

1. Takes the vessel's center of mass.
2. For every active, non-flamed-out engine, builds its thrust vector and application point(s) relative to the CoM
   (gimbals are assumed to be at neutral).
3. Solves for the best limiter coefficients with `ForceOptimizer` (a small linear-program solver).
4. Writes the result to each engine's thrust limiter (0-100%).

Notes:
- Run it again after the center of mass shifts (fuel burn, staging). Limiters stay where they were set until changed;
  the **Reset to 100%** button puts every engine's limiter back to 100%.
- Thrust capacity per engine is its rated max thrust scaled by the Isp change with ambient pressure.
  Jet engines' speed/altitude curves are not modeled.
- If no torque-free thrust exists (e.g. a single off-axis engine) nothing is changed and a message is shown.
- Only engine thrust is balanced; RCS, aerodynamics and reaction wheels are ignored.

## Settings
`GameData/EngineThrustMonitor/PluginData/settings.cfg`:

    EngineThrustMonitor
    {
        opacity = 0.6    // 0 = invisible, 1 = opaque
        x = 120
        y = 120
        visible = True
        rebalanceInterval = 3
        autoRebalance = False
        torqueToleranceFactor = 0.001
        referenceLength = 1
    }

`torqueToleranceFactor` controls the allowed residual torque as a fraction of total thrust times
`referenceLength` (in meters). Defaults are `0.001` and `1.0`.
`rebalanceInterval` is the delay in seconds between automatic rebalances and defaults to `3.0`.
Enable **Auto Rebalance** in the window to rebalance periodically. **Reset to 100%** disables
automatic rebalancing and resets every thrust limiter.

Edit it while you are not in a flight scene (the file is rewritten when you leave flight).

## Notes
- "Active" = ignited and enabled engine modules (ModuleEngines / ModuleEnginesFX). Flamed-out engines are shown in orange.
- % Max is current thrust divided by the engine's rated max thrust (`maxThrust`, for the active mode),
  so atmospheric operation of a vacuum-rated-thrust engine will show below 100% even at full throttle.
- A "Total" row is shown when more than one engine is active.
- Toolbar icon: `GameData/EngineThrustMonitor/Textures/icon.png` (38x38). If missing, a plain orange square is used.

## Building
This package contains **source only**; the DLL is not precompiled because it must be built against your own KSP assemblies.

1. Install the .NET SDK and (on Windows) the .NET Framework 4.7.2 targeting pack.
2. `cd Source`
3. `dotnet build -c Release -p:KSPDIR="C:\path\to\Kerbal Space Program"`
4. The build copies the DLL to `GameData/EngineThrustMonitor/Plugins/` and, if `KSPDIR` exists, into your KSP install.
   Release builds also copy `GameData/EngineThrustMonitor/PluginData/settings.cfg` and
   `GameData/EngineThrustMonitor/Textures/` into the KSP install.
5. Otherwise copy the `GameData/EngineThrustMonitor` folder into your KSP `GameData` directory manually
   (including `Textures/icon.png`).

## Running the calculator tests

```sh
dotnet test tests/Calctests/Calctests.csproj
```

# Engine Thrust Monitor (KSP 1.12.x)

A semi-transparent, draggable window listing every active engine on the current vessel,
with thrust in kN and as a percentage of the engine's rated max thrust.

## Controls
- **Alt+E** – show/hide the window (also the "x" button in its corner)
- **Drag the title bar** – move it
- **Opacity slider** – adjust transparency
- Hides automatically with the stock UI (F2)
- Position, opacity and visibility are saved to `GameData/EngineThrustMonitor/PluginData/`

## Notes
- "Active" = ignited and enabled engine modules (ModuleEngines / ModuleEnginesFX). Flamed-out engines are shown in orange.
- % Max is current thrust divided by the engine's rated max thrust (`maxThrust`, for the active mode),
  so atmospheric operation of a vacuum-rated-thrust engine will show below 100% even at full throttle.
- A "Total" row is shown when more than one engine is active.

## Building
This package contains **source only**; the DLL is not precompiled because it must be built against your own KSP assemblies.

1. Install the .NET SDK and (on Windows) the .NET Framework 4.7.2 targeting pack.
2. `cd Source`
3. `dotnet build -c Release -p:KSPDIR="C:\path\to\Kerbal Space Program"`
   (or open the .csproj in Visual Studio / Rider after editing the `KSPDIR` property)
4. The build copies the DLL to `GameData/EngineThrustMonitor/Plugins/` and, if `KSPDIR` exists, into your KSP install.
5. Otherwise copy the `GameData/EngineThrustMonitor` folder into your KSP `GameData` directory manually.

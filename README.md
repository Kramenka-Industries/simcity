# SimcityCargo

A BepInEx 5 plugin for Nuclear Option 0.35.2. Select the aircraft's cargo mount and add vehicles in the game's cargo selector. Recreate loadouts saved with the old `simcity_*` mounts.

| Aircraft | Full or mission bay | Front and rear bays (each) |
| --- | ---: | ---: |
| VL-49 Tarantula | 24 t | 12 t |
| UH-90 Ibis | 8 t | 4 t |
| C-75 Mercator | 130 t (stock) | — |
| MC-260 Chimera 1.2.6 (optional) | 60 t (stock) | — |

The mod keeps higher limits supplied by aircraft mods. It raises the full VL-49 and C-75 bays and the Chimera cargo bays to at least 7.9 m of clearance. The game checks fixed vehicle heights even when launchers are stowed. This accommodates HLT-CRAM and HLT-HEL. Other cargo can use the extra clearance too. The Ibis full bay gains enough width and height for LCV25 AA and AT.

Both factions can use the selected vehicle family. The default is HLT, with the MSV R9 as the only MSV exception. **Manage Cargo** offers the mobile **MSV R9 Stratolance Launcher** and, with the MC-260 mod installed, the stationary **R9 Stratolance SAM Launcher**. The stock R9 trailer stays hidden. Replace it in saved loadouts before deploying.

At 5 m radar altitude or lower, press cargo release once to queue a vehicle, even while rolling. The server waits for the ramp to open before unloading. Above 5 m, releases keep the game's normal controls.

A single vehicle unloaded from a parked aircraft follows the ramp centreline. Multiple vehicles retain the game's sideways spread to leave room for later drops. HLT-CRAM and HLT-HEL get temporary support under the front of the trailer while settling on the ground.

All vehicles use the game's ramp exit position. During ground unloading on the four supported aircraft, SimcityCargo temporarily disables contact between the departing vehicle and the walls, roof and tail along its exit path. The ramp and floor still support the vehicle. No extra spawn offset is applied.

HLT and MSV tactical ballistic missile (TBM) launchers cost **$35 million each** for conventional variants and **$90 million each** for nuclear variants. These prices are fixed. Returning an aircraft refunds only the cargo still aboard.

The host enables **Ignore Inventory for Cargo** for all factions and aircraft during play. Loading vehicles does not require or consume faction stock. This also applies when a mission changes the setting during play. The mission editor keeps the author's setting.

Choose an airbase with an active vehicle depot. Select the full Cargo Bay and open **Manage Cargo**. The game still checks available space, remaining mass, mission restrictions and price. In multiplayer, install the plugin on the server and clients. A client alone cannot change the server's inventory rules.

[MC-260 1.2.6](https://github.com/Aryx3D/Aryx-MC260-Chimera/releases/tag/1.2.6) uses [Blueprinter](https://github.com/nikkorap/NOBlueprinter-Releases/releases/tag/2.2.1) and one cargo bay. Simcity increases usable length from 13 to 16.2 m to fit six rows of Hexhounds. Other loads can use that space and may clip through the aircraft. For the Hexhound burst, load exactly eight Hexhound GMGs and eight Hexhound SAMs in one bay. The first drop starts the sequence. Each subsequent drop waits at least 0.6 seconds and until the ramp clears.

Blueprinter is optional for the base game. When present, SimcityCargo reads its public `Api.CurrentState` and listens for `Api.StateChanged` to refresh cargo bays whenever loading reaches `Ready`. No Blueprinter DLL or NuGet package is required to build the plugin.

## Configuration

In `BepInEx/config/ki.simcity.cfg`, the following preferences apply to the cargo selector. Saved loadouts keep their vehicles. When BepInEx updates a setting, filters take effect on the next selector refresh.

- Under `[Cargo]`, set `VehicleSet` to `HLT` (default), `MSV` or `Both`. The MSV R9 passes all three family filters. Name filters and bay limits still apply.
- The plugin ignores legacy `TallCargoHeightThreshold` and `TallCargoClearanceDistance` settings.
- Under `[Cargo]`, `VehicleNameDenylist` hides vehicle names containing any comma-separated term, ignoring case. The default is `hypersonic,ballistic,nuclear`. The four TBM launchers ignore the terms `ballistic` and `nuclear`. Other matching terms still hide them.

## Logging

Choose **Logging → Verbosity** in the SimcityCargo configuration manager, or edit `BepInEx/config/ki.simcity.cfg` before starting the game. In-game changes apply immediately. Each level includes the levels above it.

| Level | Additional events |
| --- | --- |
| `Errors` | Plugin errors |
| `Warnings` | Missing collision protection, integration failures and rearm mismatches |
| `Info` (default) | Startup settings and confirmed deployments |
| `Debug` | Configuration changes, bay limits, selector totals, release requests, collision protection, guidance and trailer support |
| `Trace` | Per-vehicle selection decisions, pricing, inventory, release routing and trailer motion during support |

Debug and Trace use SimcityCargo's BepInEx Info channel, so the standard file logger can capture them without enabling global debug output. The plugin timestamps informational and detailed events in UTC. Trace samples supported trailers once per game second and when suspension resumes. Switch back to Info after reproducing a problem to limit log size.

## Troubleshooting multiplayer

Set both client and server to `Debug` or `Trace`. Filter both copies of `BepInEx/LogOutput.log` for `SimcityCargo`. Match the aircraft ID (for example, `QuadVTOL1#42`) across the pilot and server logs. The pilot records `release requested`. The server records `release received` with the bay state. A pending request or a vehicle still moving down the ramp prevents another drop. Look for `deploying` to confirm the cargo count changed and `protected pairs` to confirm collision protection started.

A `Rearm station mismatch` warning identifies the affected unit, the rearmer, and the received and local weapon station counts. Compare the server and client aircraft definitions and mod versions. SimcityCargo leaves the rearm message unchanged.

## Build and install

Install the .NET 10 SDK and [BepInEx 5](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6) for Unity 6. The build uses the game's Unity and Mirage assemblies and the Harmony and Cecil versions bundled with BepInEx. The projects restore offline without NuGet packages.

On Linux, the build checks Flatpak Steam first and native Steam second. Set `NUCLEAR_OPTION_GAME` to override the detected game directory.

- `just build` compiles `bin/SimcityCargo.dll` with C# 14 targeting .NET Standard 2.1 and generates XML documentation in `bin/SimcityCargo.xml`.
- `just test` builds the plugin and checks it against the installed game's numeric fit and floor packing methods. The Chimera test uses dimensions from its 1.2.6 prefab. Deployment tests use the game’s cargo storage and simulate ramp movement and server requests. The ramp tests run the clearance coroutine with simulated aircraft parts and collision pairs in both physics modes. Lifecycle tests simulate the Blueprinter 2.2.1 API without loading optional mods.
- `just install` copies the DLL to `BepInEx/plugins/`. It renames an existing `SimcityVL49Cargo.dll` in that folder to `SimcityVL49Cargo.dll.disabled` to prevent duplicate loading. For manual upgrades, move the old DLL out of the plugins folder. Restart the game after installation.

Use `just inspect UnitCargo TryAddUnit` to inspect the game's loading checks. See the [inspector guide](tools/AssemblyInspector/README.md).

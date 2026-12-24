# HaxTethers

**Space Engineers 2 · Single-player preview** · [Contribute](CONTRIBUTING.md) · [Report a problem](https://github.com/haxwagon/SE2-HaxTethers/issues) · [MIT license](LICENSE)

[Player guide](Workshop/PlayerGuide.md) · [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3859922570) · [Release checklist](Workshop/Checklist.md)

[Feature roadmap and in-game acceptance checks](ROADMAP.md)

Nine blocks cover tow points, hinged guides and winches for 8 mm, 24 mm and 80 mm line. Tow points and winches inherit Connector50. Guides inherit CableBend50. The three sizes have separate meshes and collision shapes.

[SDK project](Mod/HaxTethers/HaxTethers.vrgproj) · [Local design gallery](preview.html)

![Mount sizes](models/Hax-Bases.png)

## Install with Pulsar

1. Subscribe to the [HaxTethers blocks on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3859922570). Wait for Steam to finish downloading them.
2. Enable **HaxTethers** in Pulsar Modern once [the catalog submission](https://github.com/StarCpt/PluginHub-SE2/pull/67) is merged. Until then the Workshop download supplies the blocks alone. Developers can use the local build instructions in the README.
3. Launch through Pulsar and activate the Workshop item under **Edit Settings → Mods** on a copy of your world. Leave any local copy of the same block project disabled. Pulsar supplies the plugin code, so leave off the `-plugins:` argument.

If the plugin reports missing or incomplete blocks, check that Steam finished updating and the item is active in this world, then reload. No placed block is required for this check.

## What works

The [tether design](docs/tethers.md) covers quick releases, guides, drum motion and suit transfers. The single-player plugin simulates each deployed winch independently. You can carry one hook while the other lines remain attached. The server applies tension and off-center torque to moving grids. With the plugin active, loaded winches, tow points and guides swivel passively and the drum turns as line moves. The base and rear port stay fixed. Rear-port inventory service and suit tools remain offline prototypes.

## Build and test

Use Windows, PowerShell 7, the .NET 9 SDK, Node.js 20 or newer, Steam Space Engineers 2 and its Mod SDK. This project targets game and SDK **4.1.1.97**. No sibling repository is required.

```powershell
./Build-Mod.ps1
./Test.ps1 -Plugin
./Start-Mod.ps1 -WithPlugin -CheckOnly
```

The SDK build stages a copy in `bin/build-<timestamp>/HaxTethers` and prints its project path. It checks the compiled meshes, nine definitions per block and both caches. The local builder loads Keen's pipeline from the installed Editor. It stages the SDK templates listed in `tools/sdk-inputs.txt` outside the package. Use `-FullSdk` for a complete SDK scan or `-SdkRoot 'D:\SteamLibrary\steamapps\common\Space Engineers 2 - Mod SDK'` for a separate installation. Review `build.log` for material, mesh, triangle and level-of-detail warnings.

Run `./Test.ps1` for the offline checks. The optional `-Plugin` switch builds the local instrument plugin, tests its embedded models and checks references against the game. Supply `-Game2Dir` to select an installed Game2 directory. Add `-Blender` for the rig tests with Blender 5 on PATH.

## Local gameplay test

In **G → Movement → Parking**, drag the **Hax Tethers** group tile onto one toolbar slot. Select the slot and use **Ctrl+Shift+mouse wheel** to cycle its variants. Individual tiles select a single variant.

Close the game first. Run `./Start-Mod.ps1` for the latest local content build, or `./Start-Mod.ps1 -WithPlugin` to include the prototype. The check-only command above checks local files without launching. Use a disposable creative world. Search the build menu for **Hax** and verify placement, collision, rotation and reload before relying on a block. In-game loading of this separate package is unverified.

### Winch controls

With the tip stowed, select a powered drum in **Grid → Control Panel** and choose **Hook**, **Magnetic** or **Auger**. Use **F** within 3 m to take the tip. Carry it to pay out line. Press **F** in free space to drop it. A loose tip keeps its motion and responds to gravity. Look directly at it and press **F** to pick it up.

- **Hook** attaches with **F** to a completed matching tow point, including on the same carrier or an unpowered grid. Press **F** at the occupied point to take it back.
- **Magnetic** attaches with **F** to finished armor on your own ship or another owned grid. The drum itself is excluded. **Lock** needs a loose pad touching a built surface. **Auto-lock** can catch a loose pad. **Unlock** delays auto-lock for three seconds.
- **Auger** accepts terrain. Press **F** to install or remove it and stay close for three seconds each way. Mining away its support can free it.

**Reel in**, **Reel out** and **Go to length** keep running after leaving the panel, until the destination, a stall, power loss or **Stop**. Adjust **Minimum length**, **Maximum payout** and **Target length** per drum. The loose line parks at 0.15 m. Attached lines retain at least 1 m. The maximum is 100 m. Lowering it leaves deployed rope in place. Reeling runs at up to 1.5 m/s.

Add actions to the ship toolbar or choose **Control winch** for one drum. Hold left mouse to reel in or right to pay out. Release to stop. Magnetic actions are available for magnetic tips only. The mouse tool uses the stock piston input and may show a piston label in the HUD.

On foot, **Left Alt + Home** provides alternate targeting. Hold **Left Alt + Page Up** to reel in or **Left Alt + Page Down** to pay out. **Left Alt + Delete** drops a held tip or unlocks the selected magnet. Hooks and augers require manual removal. Alt+Tab should keep the tip in hand. Entering a seat drops it at the last hand position.

### Swivels and guides

Carry a tip within 3 m of a matching guide and aim at it. Press **F** to route the rope through its center. Press **F** on the same guide while carrying the end to remove that bend. A guide can serve one line at a time. Take up slack to see the head follow the nearest segment. The guide follows the tangent between both legs. A snug line can turn an unpowered head. The drum still needs power for powered travel.

The heads can turn through 360°. Elevation stops are ±20° at the winch, ±28° at the tow point and ±6° at the guide. These are prototype settings based on the rig travel. Heavier fittings turn more slowly. The head holds its angle when slack. Clearance uses sampled ray checks, and the underlying block retains its fixed placement collider. Moving parts and the guide keeper do not have individual rotating collision hulls.

### Loads and multiple drums

| Line | Working mass at 1 g | Working tension | Motor stall | Break |
|---|---:|---:|---:|---:|
| 8 mm | 1,000 kg | 9.81 kN | 14.715 kN | 49.05 kN |
| 24 mm | 10,000 kg | 98.1 kN | 147.15 kN | 490.5 kN |
| 80 mm | 100,000 kg | 981 kN | 1,471.5 kN | 4,905 kN |

Each drum works independently. Three evenly loaded vertical 80 mm lines can support 300,000 kg at 1 g at their working rating. Changing the angle, center of mass, acceleration or slack changes the load on each line. Stop one drum before starting another if you want to tension them individually. A stopped drum holds length and can still be overloaded.

The plugin tracks up to 16 bends and applies forces to the endpoints and contact grids. Thin or fast crossings can be missed. An unresolved path suspends force and can let a load fall. The line remains assigned so you can pay out or reposition. Settings and deployed lines are session-only. Read the [winch test scenarios and limits](docs/winch-scenarios.md) before testing lifts.

### Survey and model preview

Hold **Left Alt** and use **K** to pick a block on each of two grids, **Y** to switch line size, **J** to set the rest length and **L** to toggle the survey line. The survey measures the line without applying forces.

**Left Alt+B** cycles the inspection models. Keep Left Alt held and press **P** to pin a preview, **O** to toggle playback or **X** to clear it. The preview has no collision. Game shortcuts can also respond to these keys.

## Editing

Edit the Blender sources under `models/blocks`. Run the following commands from the repository root to regenerate the SDK geometry and the inspection models.

```powershell
blender -b --factory-startup --python-exit-code 1 --python ./models/export.py
blender -b --factory-startup --python-exit-code 1 --python ./models/export.py -- --mounts-only
blender -b --factory-startup --python-exit-code 1 --python ./models/inspection.py
```

Keep project and asset IDs stable. Commit the source assets and their metadata together. Generated SDK references, packages and plugin binaries are ignored. The bundled prototype helper code is covered by [Keen's license](licenses/Keen-prototype.txt).

## Source distribution

This is a development build for Windows. Use a copy of your world. The SDK project supplies the block content. The companion plugin supplies the live behavior. The [contributor guide](CONTRIBUTING.md) explains how to build and test with a local Pulsar source folder. PluginHub and Workshop publication are separate steps.

Original Hax work is available under the [MIT license](LICENSE). Retain the [Keen prototype notice](licenses/Keen-prototype.txt) for the bundled helpers. External dependencies, the game, the SDK and assets referenced from the game keep their own terms.

## Profile files

For custom key bindings use `%APPDATA%/SpaceEngineers2/HaxTethers/keys.json` or the `HaxTethers` folder under your custom `-appData` path. Copy any existing bindings from your previous plugin folder. The same folder contains `keys.log` and up to five session logs. Input uses Windows APIs. Pulsar allows Windows and Proton. Proton has not been tested.


## Control panel groups

Select winches of any size together to choose a tip, run their drums or change one length setting. Each winch keeps its own remaining limits. Lock and auto-lock appear when every selected tip is magnetic. Stow lines before changing tips. Mixed means the selected blocks have different settings. Choose a value to apply it to the group.

# HaxTethers · Winches & Tow Points

Rig a salvage deck with matching winches, tow points and guides.

**This item adds nine hardware blocks. Deploying a line, moving a load and using the tip controls require the separate HaxTethers plugin.**

## Install with Pulsar

1. Subscribe to the [HaxTethers blocks on Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3859922570). Wait for Steam to finish downloading them.
2. Enable **HaxTethers** in Pulsar Modern once [the catalog submission](https://github.com/StarCpt/PluginHub-SE2/pull/67) is merged. Until then the Workshop download supplies the blocks alone. Developers can use the local build instructions in the README.
3. Launch through Pulsar and activate the Workshop item under **Edit Settings → Mods** on a copy of your world. Leave any local copy of the same block project disabled. Pulsar supplies the plugin code, so leave off the `-plugins:` argument.

If the plugin reports missing or incomplete blocks, check that Steam finished updating and the item is active in this world, then reload. No placed block is required for this check.

## Install the block content

1. Enable HaxTethers for a new single-player Creative world or a copy of an existing save. This preview targets Space Engineers 2 **4.1.1.97** on Windows. The other Hax mods are optional.
2. Open **G** and search for **Hax Tethers**. Open G → Movement → Parking. Place a winch and a matching tow point on opposite sides of a cargo bay. Keep the line path clear.

- Choose matching winches, tow points and guides for 8, 24 or 80 mm line.
- Keep one Hax Tethers group on your toolbar and cycle variants with Ctrl+Shift+mouse wheel.

## Use the companion plugin

Carry the hook around a load, connect it to a matching tow point and reel in from the cockpit. The companion plugin also offers a magnetic pad for finished grids and an auger for terrain.

**Before you run it** — A plugin runs code with access to your computer. Only use a build you trust. The Workshop download contains no plugin DLL. Enable the plugin for these controls.

If you have the source checkout, follow the build steps in the mod README. Close SE2 and launch with `./Start-Mod.ps1 -WithPlugin` from the mod folder in PowerShell 7. Use the local project in a separate test world with the equivalent Workshop copy disabled.

1. Choose a tip on a powered, stowed winch in **Grid → Control Panel**. Within 3 m press **F** to take it. Press **F** in empty space to drop it.
2. Use **F** on a matching tow point to hook or unhook. The magnet accepts finished owned armor, including your own ship. The terrain auger takes three seconds to drill in or out.
3. Set a target length and choose **Go to length**. Use **Stop** to hold. Toolbar **Control winch** reels in on left mouse and pays out on right. Panel commands continue after you leave.

Carry the tip to a matching guide and press **F** within 3 m to add or remove a bend. Loaded heads swivel toward the local line direction. The plate stays fixed. Give the head space to turn because its collision checks are approximate.

## Limits and troubleshooting

In the simulation, one vertical line at 1 g is rated for 1,000, 10,000 or 100,000 kg by size. Angled and uneven loads reduce capacity. Fast crossings can miss contact. A blocked route can suspend force. Deployed lines are session-only. The keeper stays closed visually and suit transfers remain experimental.

- **Missing block** — Check the world’s active mods, restart SE2 after the download, then search for **Hax Tethers**.
- **Block visible, extra controls missing** — Check how you launched SE2 and whether the plugin was built for your game version. A normal Workshop launch supplies the content alone.
- **Reporting an issue** — Include the game build, mod version or update date, whether you used the plugin, the steps you took and what happened. Remove identifying details from screenshots and logs.

## Update or remove

Keep a separate backup before changing mods. Unload and stow each line. Remove the custom blocks on a copy of your save while the content is still enabled. Save, exit and reopen that copy with the mod disabled. Check the grid before unsubscribing. To disable the local plugin, quit the game and start normally through Steam without the plugin launch option.

# Winch acceptance tests

Use a disposable single-player creative world with the plugin enabled. Start with one powered 24 mm drum, a matching tow point, an armor box on a separate grid, a seat and a flat deck. Own all grids. Repeat with 8 mm and 80 mm hardware. Leave room for the load to fall. Use a station as the fixed end for the first lift.

**Evidence** means the scope of the test. **Offline** covers some or all of the underlying math or input state. **Game** means the result depends on SE2. **Gap** identifies limits even if a simple case works. Every row still needs a live test. Record the tip, size, deployed length, tension, view, gravity, commands and first unexpected frame.

## First pass after every change

| Test | What to do | Expected result | Evidence |
|---|---|---|---|
| Hand and focus | Take a tip with F, walk, Alt+Tab twice, then open and close the terminal. Repeat on a moving ship. | The tip stays held. No duplicate F, launch or sudden payout on return. | Offline + game |
| Seat | Enter a seat in first person with a tip in hand. Switch to third person and zoom out. | The loose tip starts near the last hand position and never follows the external camera. | Game |
| Drop and catch | Move sideways and press F into empty space. Catch the tip again. Repeat in gravity and space. | It keeps its initial motion, falls in gravity, swings on a taut line and can be picked up. | Offline + game |
| Hook | Try wrong size, occupied mount, then a free matching tow point on an unpowered ship. Use F at the attached point. | Only a valid free point accepts the hook. Manual removal returns the hook to hand. Remote unlock cannot release it. | Game |
| Magnetic | Press F on finished armor on the same ship, then on another ship. Try the winch itself, terrain and incomplete blocks. | Valid armor holds. Invalid surfaces leave the pad held. Unlock releases it. Auto-lock waits through its cooldown. | Offline + game |
| Auger | Drill terrain with F. Walk away mid-install, retry, interrupt removal and then finish. Mine away the anchor. | Only terrain accepts the auger. Installation and removal each take about three seconds. Interrupted removal keeps the anchor. Lost ground frees the line. | Offline + game |
| Motor | Set maximum 8 m and target 4 m. Start reel out, close the panel and select a different block. Go to length, then reel in. | Stops at 8 m, 4 m, then stows at the default minimum. Reducing maximum below deployed length never teleports the tip. | Offline + game |
| Changing load | Pay out with auto-lock enabled until the magnet catches a plate. Separately, start removing an auger while a drum is running. | The previous motor command stops. The new attachment or released tip needs a fresh command. | Game |
| Toolbar | Assign reel in, reel out, stop and mouse control. Switch tools with a mouse button down. Try magnetic actions after changing to hook. | Left reels in, right pays out. Releasing stops momentary drive. Latched commands persist. Stale magnetic actions cannot release a hook. | Action registration + game |
| Around a hull | Carry a tip around two corners, drop it out of sight and retract. Repeat with slack, then with the carrier moving. | The free end follows the last leg, rounds each edge in reverse order and stows. Watch for a shortcut through armor or a snag at the last edge. | Offline + game |
| Strap down | Walk over a crate to a tow point on the same carrier. Reel in, stop, accelerate the carrier and pay out. | Slack sags. A tight line presses on the crate and stalls. A line attached only to its own ship cannot propel the ship. A smooth crate can slide sideways. | Offline + game |
| Brake | Suspend a load. Cut power while reeling, then restore it. | The motor stops, line length holds and tension continues. Restoring power does not restart a latched command. Overload can still break the rope. | Game |
| Obstruction | Wedge a line where no route can be resolved. Pay out, then clear the obstruction. | An existing attachment stays assigned. The blocked status warns that pulling force is suspended. Check for a dropped load or shock on recovery. | Offline + gap |

## Check the moving hardware

1. Put a winch and tow point on differently oriented surfaces. Walk around the winch with a taut line through a complete revolution. Check the rear port and plate stay still and the head takes the short turn at the angle boundary. Compare 8, 24 and 80 mm response.
2. While carrying the tip, press F on a matching guide. Move the free end and check the guide aligns with both legs. Try a mismatched guide. Remove the bend by pressing F again.
3. Pull around a corner and watch the fairlead turn to the first bend. Pay out slack, then cut power under load. Check the bearing stays free to respond to tension and the brake holds drum length.
4. Test a wall immediately beside the head. Verify the angular stop and check for clipping between the sampled clearance points. Stow the tip, then pick it up from the rotated outlet.
5. Exit to menu with a closed Hax dock, another attached line, a stowed hook and a moving cable visible. Reload and exit the game. Check for render lifetime errors in both logs.

## Loading and motion

At 1 g the working ratings are 1,000 kg, 10,000 kg and 100,000 kg per vertical line. Tension is a force. A line at angle θ from vertical contributes **tension × cos θ** vertically. With three equally loaded 80 mm lines that gives 300,000 kg vertically or 150,000 kg at 60° from vertical. A slack leg contributes zero. Each drum senses its own line, with no automatic equalizer.

| Test | What to watch for | Evidence |
|---|---|---|
| Equal lift | Start at half rating, then reach rated load. Compare one drum with three vertical drums around the center of mass. At rest the sum of vertical pulls should approach weight. | Offline + game |
| Unequal lift | Shorten one leg, shift cargo off-center, then let one leg go slack. The short leg takes more tension and can stall or break first. Remaining legs take the shock. | Offline + game |
| Light load | Attach the largest drum to a small grid away from its center. It should turn as it is pulled. Both reactions are limited together if the simulation step is too large. | Offline + game |
| Swing and tow | Tow from the nose, then from one side. Brake the lead ship. The follower can coast past while slack. The line cannot push the ship away. | Offline + game |
| Snatch load | Let a load fall through slack, then catch it. Repeat with increasing drop. A stopped drum can still see a peak above break load. Other drums stay independent. | Offline + game |
| Mooring | Use separate terrain augers or matching mounts on anchored grids. Tighten one at a time. Pulse lateral thrusters, then remove one attachment. | Offline + game |
| Crossing ship | Drive an owned third ship slowly across a taut line between ships. Repeat at increasing speed. Check the reaction on all three grids. | Offline + gap |
| Multiple contacts | Try a rolling crate, two boxes, a concave hull, a narrow rail, a thin plate and a moving corner. Watch which side the rope chooses when slack returns. | Gap |
| Lifecycle | Grind a mount, split a grid, change ownership, unload the world and reload. Affected lines must fail independently without leaving phantom forces. | Game + gap |

## Known limits and next work

1. Contact uses sampled rays and up to 16 bends. It can miss a thin or fast crossing, switch sides around complex hulls, or lose support when it cannot resolve a path. A blocked line can let cargo fall. Test continuous collision and persistent sliding contacts before relying on high-speed catches.
2. Contacts are frictionless. There is no grip around a drum, rope-on-rope collision, knot, pulley advantage, abrasion or moving keeper. Use opposing straps to restrain lateral movement.
3. The tip is a constrained point. The rendered slack line has sampled motion. The solver does not simulate distributed rope mass or recoil along a snapped rope. The drum and load limits are gameplay tuning.
4. Deployed lines, settings and attachment state are session-only. Grid rebuilds and ownership changes can invalidate an endpoint. Save/load restoration and multiplayer authority need separate tests.

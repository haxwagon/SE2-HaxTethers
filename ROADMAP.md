# HaxTethers roadmap

The plugin drives nine SDK blocks, 30 articulated mount parts and 27 tip models in single player. The [tether design](docs/tethers.md) also covers planned suit inventory and guide routing.

## Acceptance checks for the winch

Follow the [winch scenario checklist](docs/winch-scenarios.md) in a disposable world.

- [ ] Compare a parked winch in the normal launcher and the assets-only launcher. Watch for black triangles while parked, tabbed out and moving.
- [ ] On all three diameters, grab the hook and route the line over a hull to a tow point on the same carrier. Check the load, automatic stall and payout.
- [ ] Run an owned third hull slowly into a taut span between two ships. Check deflection, drag on all three bodies and clean overload release. Test high speeds separately.
- [ ] Lock the pad onto armor, unlock it and test the auto-lock cooldown. Check that voxel surfaces never accept a pad.
- [ ] Drill the auger into a planet and an asteroid. Interrupt removal, then unscrew completely. Test contact loss while mining.
- [ ] Improve continuous collision detection, multiple simultaneous obstacles and sliding contact over complex hulls.

## Work to verify on the prototype

- [ ] Place and reload each 8 mm, 24 mm and 80 mm tow point, guide and winch. Check the larger heavy base, scaled controls and line thickness. Verify all sizes use the same small rear connection where applicable.
- [ ] Check 360° rotation and independent elevation under load. Show the bare tow point and its quick-release plug when rigged. Animate the guide keeper around a continuous line and feed the winch line directly onto the drum.
- [ ] Verify a guide remains mechanical only, with no conveyor port or terminating connector. Reject mismatched line sizes. Test opening the keeper on a slack rope and refusing it under tension.

## When block animation, physics and character controls are available to mods

- [ ] Connect the solver to each authoritative physics step. Apply balanced forces and torque at actual attachment points, including the guide reaction. Test slack, spin, payout, powered retrieval, braking, power loss and overload. A broken line must deliver no further impulse.
- [ ] Implement release and attachment from both ship and suit controls. Keep a mechanical-only line usable with inventory service off. Test EVA drift, emergency release, death, seat entry and loss of the anchor.
- [ ] Persist line identity, routing, endpoints, drum length and drive state. After streaming, a grid split, a block rebuild or reload, revalidate every participant before restoring tension. Reject stale attachments.
- [ ] Replace preview hooks with supported block controls and rendering. Keep IDs stable and test the same save with the prototype plugin removed.

## When tool work and conveyor transfers can be committed together

- [ ] Register rear ports on tow points and winches as real connections. Route authorized welding parts from the ship and grinder returns back to it through the suit line. Enforce small-port filters, ownership, power and capacity on every transaction.
- [ ] Support multiple item types per tool action. Cut the line during welding and grinding, fill the destination and revoke access. Verify exact work and inventory changes or a complete cancellation, with no duplicate parts.

## When multiplayer exposes physics and inventory authority

- [ ] Make the server own endpoints, tension, breakage, winch commands and tool transactions. Clients render the replicated line. Publish the current rope and drum state to late joiners.
- [ ] Have two players contest a winch, disconnect the wearer under load, then reconnect during a tool request. Check one force application per tick, immediate release when needed and exactly one inventory result. Reject unauthorized reattachment.

## Recording a pass

Keep each box open until the behavior works in game. Record the SE2 build, mod revision, test world, steps and observed result here or in a linked test log. For multiplayer, include host and client observations. Test a dedicated server separately before claiming support.

# Tethers

A tow point accepts the matching 8 mm, 24 mm or 80 mm hook. The powered winch feeds line straight from its drum. The loose tip can also be a magnetic pad or terrain auger. The guide is designed to route a continuous line through a hinged keeper. It has no rear port and never terminates the line. With the local plugin, press F while carrying the tip to route the line through a matching guide. Suit attachment remains an offline prototype.

| Model | Light | Heavy | Industrial |
|---|---:|---:|---:|
| Diameter | 8 mm | 24 mm | 80 mm |
| Rated mass at 1 g | 1,000 kg | 10,000 kg | 100,000 kg |
| Spring | 9,810 N/m | 98,100 N/m | 981,000 N/m |
| Damping | 3,924 N·s/m | 39,240 N·s/m | 392,400 N·s/m |
| Break load | 49.05 kN | 490.5 kN | 4,905 kN |
| Tow point or winch plate | 0.50 m | 0.75 m | 1.50 m |
| Mechanical guide plate | 0.25 m | 0.50 m | 1.00 m |

See the [winch scenarios](winch-scenarios.md) for the motor limits and in-game tests. These are prototype parameters. Both tow points and winches keep the same 0.50 m rear port and scale their controls with the base. The head can turn through 360° with independent elevation. In the separate block files frames 1 through 121 demonstrate the swivel. Continue to frame 147 for plug release or frame 141 for an open keeper.

The offline solver samples the point velocity on each body, including rotation about its center of mass. One optional guide redirects both legs under a shared load and receives the balancing reaction. Slack produces no push. At the break load the rope snaps before applying that tick's impulses. No bracket damage is applied. Provide a fresh lifetime token after a block, body or grid changes. Recheck all live participants before consuming any pending batch.

A drum command applies once with its simulation sample. Positive speed pays out and negative speed reels in. The caller supplies the verified minimum, capacity and speed limit. Payout changes rest length and damping. Wrong endpoints or out-of-range drive commands leave the length alone. Use `DisconnectAt` for a tow-point release and `QuickRelease` for the suit. A keeper lift requires a clear mechanism and measured zero load.

A harness service link can be disabled without disconnecting the mechanical line. The transaction fixture pulls consumed welding parts and returns grinder recovery through a verified small port. A native adapter must commit actual work and inventory together, recheck access, ownership, capacity, power, port filters and topology, and roll back on cancellation. The existing offline transaction accepts one item definition per operation. Multi-item work and unverified transactions remain blocked. A native conveyor network, player controller and force application still need engine verification.

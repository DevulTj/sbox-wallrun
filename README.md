<div align="center">
  <img src="Assets/thumb.png" alt="Wall Running" width="450">

  <h3 align="center">Wall Running</h3>

  <p align="center">
    Pilot-style movement for Sandbox, built with <a href="https://sbox.facepunch.com">s&box</a>.
    <br />
    <a href="https://steamcommunity.com/sharedfiles/filedetails/?id=3841934228"><strong>Get it on the Workshop »</strong></a>
  </p>
</div>
<br/>

Wall running, double jumps, slides and mantling for every player on the server.

## Moves

| Move | How |
|------|-----|
| **Wall run** | Jump at a wall and steer along it. Crouch or steer away to drop off. |
| **Wall jump** | Jump while on a wall, or just after leaving it. |
| **Double jump** | Jump again in the air. It turns you toward where you are steering. |
| **Slide** | Crouch while sprinting, or land crouched at speed to keep your momentum. |
| **Mantle** | Push toward a ledge you are looking at to climb onto it. |
| **Ledge hang** | Fall past a ledge while facing it. Forward climbs, jump kicks off, crouch lets go. |
| **Lurch** | Tap a new direction just after a jump to bend your momentum toward it. |

A fast fall ends in a hard landing that leaves you unable to move for a moment. Landing crouched avoids it.

In third person, and to other players, the body turns along the wall, leans out from the hips and runs on it.

## Server settings

Admins get a **Wall Run** page under **Server** in the spawn menu's settings. Every change applies to everyone and is announced in chat.

| Setting | Default | What it does |
|---------|---------|--------------|
| Wallrun Movement | On | Off puts everyone back on normal movement. |
| Speed Scale | 1.5 | Multiplies every speed, height and gravity. |
| Fall Damage | Off | Off, players never take fall damage while this movement is on. |
| Wall Running | On | Running along walls and jumping off them. |
| Wall Run Length | 1 | Multiplies how long a wall run lasts. 1 is 1.75 seconds. |
| Same Wall Lock | On | The wall you last left can't be run on again until you touch the ground or another wall. |
| Double Jump | On | A second jump in the air. |
| Mantling | On | Climbing onto ledges and hanging from them. |
| Sliding | On | Slides and slide hops. |
| Hard Landing | On | The stun after a fast fall. |

Settings start at their defaults each session.

## How it's built

The addon is three scripts in `Assets/scripts`, with no compiled code:

- `wallrun.csx` is the move mode. It replaces the walk mode; noclip, ladders, water and seats still take over when they apply.
- `wallrun_fx.csx` is the sounds, sparks and dust.
- `wallrun_settings.csx` is the server settings and their page.

The numbers that shape the movement are constants at the top of `wallrun.csx`.

To work on it, open `wallrun.sbproj` in the s&box editor and press play. Script edits hotload.

## License

Feel free to learn from it and use parts in your own s&box projects.

[MIT](LICENSE) - Copyright (c) 2026 devultj

## Issues

If you find a bug, open an issue. Check that one doesn't already exist first.

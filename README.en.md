# ETS2 Adaptive Beam  `v1.2.0`

[中文](README.md) | **English**

> Adaptive headlights for Euro Truck Simulator 2 1.62: low beam, high beam and roof spots sweep with
> the steering wheel. Shipped as a game plugin (`bin/win_x64/plugins`), loaded automatically, no admin rights.

## v1.2.0: no calibration any more

| | v1.1.0 | **v1.2.0** |
|---|---|---|
| Finding your lights | screen diffing (nudge and watch) | **structural memory scan** |
| Per game launch | calibrate every time | **nothing to do** |
| Day / night | often failed in daylight | **works in both** |
| Performance | stuttered while calibrating | **no screen capture, no stutter** |

Measured: `1398 records -> 35 light runs` (35 real head-light groups found among thousands of candidates).

## Install

Copy `plugin\ETS2AdaptiveBeam.dll` and `panel\BeamOverlay.exe` into
`...\Euro Truck Simulator 2\bin\win_x64\plugins\`, then start the game.
The plugin launches the panel silently in the background.

## Use

| Action | Result |
|---|---|
| start the game | lights are scanned automatically (~3 s), panel runs hidden |
| drive and steer | beams follow (22° by default) |
| **F6** | show / hide the settings panel |
| change a slider | applies within a second, no restart |
| quit the game | the panel exits with it (Steam no longer stays "in game") |

### Panel controls

| Control | Range | Effect |
|---|---|---|
| **Deflection** | 0-40° | how far the beam swings at full lock (22° feels natural) |
| **Smoothing** | 0.05-1.0 | lower = snappier, higher = softer |
| **Enabled** | on/off | turning it off restores the beams immediately |
| **Rescan** | button | re-detect lights after changing truck or save |

## Known limitations

1. **AI trucks' beams also swing**, because the player and the AI use the same class of light
   records and the plugin writes to all of them.
2. **Exclusive fullscreen may hide the panel** (it is a topmost window) - use borderless windowed.
3. **The panel does not capture input**: the game may still react to WASD while it is open.
4. **ETS2 1.62.3.x (64-bit) only**; a game update can change the memory layout.
5. Multiplayer: this edits client memory - **use at your own risk**.

## Hotkeys

| Key | Action |
|---|---|
| **F6** | show / hide the panel (Esc also hides) |
| F8 | toggle following on/off |
| F9 | rescan lights |

## Configuration

`plugins\ETS2AdaptiveBeam.ini` (the panel writes it for you):

```ini
[beam]
maxyaw=22.0      ; deflection
smooth=0.25      ; smoothing
enabled=1        ; master switch
hotkey=119       ; F8
recalhotkey=120  ; F9 rescan
lightlow=1630    ; telemetry byte for "low beam on" (0x62E)
steer_offset=956 ; steering field offset (0x3BC)
```

## How it works

1. ETS2 1.62 has no adaptive headlights: `accessory_head_lights_data` stores static Euler angles.
2. Record layout: `+0x20` left rotation, `+0x2C` right rotation, `+0x60` range/angle/aspect.
3. One head-light set = 5 consecutive records with a `0xB8` stride.
4. **v1.2.0 identification**: scan for "plausible range/angle/aspect + plausible rotation +
   at least three consecutive records" -> 35 real records (same count as NecroCX Light Panel reports).
5. Every frame: write `+0x2C` = `base + steering * maxyaw * smoothing`, never accumulated.

## Build

```bat
build\build_plugin.bat
csc /target:winexe /out:panel\BeamOverlay.exe src\BeamOverlayPanel.cs
```

## Troubleshooting

| Symptom | Fix |
|---|---|
| Beams do not move | check the log for `scan: N records -> M light runs`; M = 0 means nothing was found |
| Panel does not appear | make sure `BeamOverlay.exe` is in the plugins folder, press F6, use borderless windowed |
| Steam stays "in game" | fixed (panel exits with the game); otherwise kill `BeamOverlay.exe` |
| Not following after a truck change | press Rescan in the panel or F9 |

## Roadmap

- panel takes over keyboard/mouse (ReShade style)
- affect only the player's truck
- colour temperature / range / spread (parity with NecroCX)
- real in-game UI via a D3D11 `Present` hook

## License

MIT, see [LICENSE](LICENSE).
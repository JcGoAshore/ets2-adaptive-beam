# ETS2 Adaptive Beam  `v1.1.0`

[中文](README.md) | **English**

> Adaptive headlights for Euro Truck Simulator 2 1.62: low beam, high beam and roof spotlights sweep with the
> steering wheel, lighting up the inside of a corner before you get there.
> Ships as a game plugin DLL (`bin/win_x64/plugins`) loaded on startup — **no administrator rights, no console
> window**, works in multiplayer.

```
steering wheel  ←  SCSTelemetry shared memory  →  plugin  →  beam yaw written to memory  →  light sweeps
```

## Preview

| Steering centred | Steering full left |
|---|---|
| ![center](docs/shots/center.jpg) | ![left](docs/shots/left.jpg) |

Measured in game (steering only, camera untouched): steering `+0.973 → −0.814` produced a monotonic shift of the
lit-area centroid from `0.573 → 0.458`.

---

## Install

### Option A — settings panel (recommended)

1. Run `panel/BeamPanel.exe`
2. Make sure **Plugin folder** points to `...\Euro Truck Simulator 2\bin\win_x64\plugins`
   (it auto-detects via the Steam registry)
3. Click **Install / Update plugin** (it also copies the panel into the plugin folder so the game can open it)

### Option B — manual

Copy `plugin/ETS2AdaptiveBeam.dll` into:

```
<game folder>\bin\win_x64\plugins\
```

> Uninstall: delete that DLL. The game returns to stock behaviour.

---

## Player guide — how to make every light follow, whatever you switch on

The plugin is **enabled by default**: it works as soon as the game starts, no switch to press.
With the lights off it is simply idle and follows immediately once you turn them on.

### Step 1 — get in the truck, turn the lights on, calibrate once

```
load your save -> start the engine -> turn the lights on -> stop, keep the wheel still
```

- **Turn low beam + high beam + roof spots on once** so every light set gets recognised
- The plugin **starts calibrating about 90 seconds after launch** (at most 5 attempts, so it never
  captures the screen while the game is still loading)
- Want it now? Just press **F9** in game
- On success a "calibration succeeded" toast appears and the log shows `calibrate: using N unit(s)`

### Why one calibration is enough

The plugin writes to a **whole "beam-group run"** — one head-light set contains five groups
(low / high / front aux / roof / front-roof) and all five are rotated together, **independently of which
group happens to be switched on**.

So: **once calibrated, switching low beam / high beam / roof spots on and off always follows**, no extra key
presses.

### When to press F9 again

- changed truck, changed save, switched to a bus
- installed a new aftermarket light (its group run was not known yet)
- after a game update
- one light type suddenly stops following

> **F9 merges**: newly found runs are **added**, already recognised ones are **kept**.
> So you can go "switch this light on -> F9" one group at a time until everything follows.

### Notes

- Calibrate while **stopped and the scene is still**; driving, rain or traffic keep changing the picture and the
  plugin deliberately waits (log: `scene is moving`)
- **Every game launch needs one calibration** (memory addresses change each time)
- Failures pop up a toast explaining why: no lights / scene moving / not in the truck yet / automatic attempts used up
  (then press F9)

---

## Hotkeys

| Hotkey | Action |
|---|---|
| **F6** | show / hide the in-game settings overlay (default, configurable; Esc also hides) |
| **F8** | enable / disable following (configurable) |
| **F9** | recalibrate (merge mode) |
| **F10** | diagnostic dump (writes beam-group pointer info to the log, for development) |

## Toasts and panel

- **Toasts are independent**: on game start the plugin launches a **windowless background process** (tray icon only)
  that shows the toasts — you do not need to press F6 first
- Events: enabled / calibration succeeded / calibration failed (with reason) / on / off / vehicle changed
- Press **F6** for the settings overlay (borderless, on top of the game, never steals focus)
- Tray icon: double-click opens the panel, right-click to exit

---

## Configuration

`ETS2AdaptiveBeam.ini` next to the DLL. **Saved changes apply within about a second, no restart needed:**

```ini
[beam]
maxyaw=25.0      ; maximum beam deflection at full lock, 18-30 is a good range
smooth=0.30      ; smoothing, lower = snappier (0.05-1.0)
enabled=1        ; master switch
hotkey=119       ; F8
recalhotkey=120  ; F9
dryrun=0         ; 1 = read-only: scan and log, never write memory
groups=11111     ; low / high / front aux / roof / front-roof; 0 = that group does not follow
recalnow=0       ; panel sets it to 1 to request a re-calibration
steer_offset=956 ; offset of the steering float inside SCSTelemetry (set by "Steering calibration")
panelkey=117     ; F6, opens the panel
panel=           ; panel exe path (written by the panel)
```

> Different `scs-telemetry` builds may use a different shared-memory layout. If the beams never move,
> press **Steering calibration** in the panel (hold full left 4 s, then full right 4 s) — it re-detects the offset.

## Settings panel

`panel/BeamPanel.exe`:

- **in-game overlay on F6** — no alt-tabbing
- deflection / smoothing sliders, hotkey recording
- **Steering calibration** — works with any scs-telemetry build
- **Test toast**
- read-only mode, one-click recalibration, live log, install/uninstall
- exits with the game, single instance

---

## How it works (verified on the live game)

1. ETS2 1.62 has **no** adaptive-headlight support: `accessory_head_lights_data` only holds static Euler angles read
   once when the truck spawns.
2. Beam records are located by the `(range, angle, aspect)` fingerprint; the record base is `hit − 0x60`.
3. Layout inside a group: `+0x20` left-beam Euler angles, `+0x2C` right-beam, `+0x38` specular colour,
   `+0x44` colour ÷ 4, `+0x60` range / angle / aspect.
4. Groups are laid out **contiguously with a 0xB8 stride**; the plugin splits them into "runs" instead of assuming
   a fixed count of five, so modded lights are covered too.
5. Writing `+0x24` (yaw) changes the beam in real time: a 40° nudge moved the lit centroid by −0.117 and restoring
   brought it back exactly. Always write `base + offset`.
6. Steering comes from the `SCSTelemetry` shared memory (`scs-telemetry.dll`), default offset **`0x3BC`**, float,
   `±1.0` at full lock, **device independent** (keyboard, wheel, gamepad).

More detail in [docs/technical-notes.md](docs/technical-notes.md) (Chinese).

## Build

Visual Studio 2019/2022 with the C++ desktop workload, and .NET Framework 4.x:

```bat
build\build_plugin.bat    :: -> plugin\ETS2AdaptiveBeam.dll
build\build_panel.bat     :: -> panel\BeamPanel.exe
```

## Troubleshooting

| Symptom | Fix |
|---|---|
| Beams do not follow | Check `plugins\ETS2AdaptiveBeam.log` for `using N unit(s)`; if missing, stop, turn lights on and wait, or press F9 |
| One light type does not follow | Switch that light on, press F9 (it merges) |
| Always `nothing stands out` | Be in the truck, lights on, vehicle stopped; or run **Steering calibration** in the panel |
| Game stutters / freezes | Auto calibration now starts 90 s after launch and gives up after 5 attempts; if it still misbehaves, delete the DLL |
| Stops working after a game update | Press F9; if that fails the memory layout changed (see technical notes) |

## Compatibility and risk

- Target build: **ETS2 1.62.3.x (64-bit)**. Other versions may use different offsets.
- Multiplayer (HaulMP and similar): this modifies client memory. If the server validates memory or behaviour you may
  be flagged — **use at your own risk**.
- Not affiliated with SCS Software. Not for commercial redistribution.

## Repository layout

```
plugin/   compiled plugin DLL
panel/    settings panel executable
src/      sources (C++ plugin, C# panel)
build/    build scripts
tools/    reverse-engineering helpers
docs/     technical notes and screenshots
legacy/   data-mod fallback (does not steer, offline only)
```

## Known limitations (this version is usable but not polished)

1. **Recognising which beam set belongs to your truck still uses the visual method** (nudge a set, watch the screen).
   Consequences:
   - **one calibration per game launch** (addresses change every time)
   - after changing your light setup you may need to press F9 again
   - rain, traffic or a moving picture make calibration give up and retry later
2. **Only applies to the truck you are currently driving** — changing truck/save/bus requires recalibration.
3. **Built for ETS2 1.62.3.x (64-bit)**. A game update can change the memory layout; press F9 first,
   and if it still fails the plugin needs an update.
4. **The steering offset defaults to `0x3BC`** (layout of this machine's `scs-telemetry`).
   If your version differs, run **Steering calibration** in the panel once.
5. **The panel is a topmost window, not real in-game UI**: it shows fine in borderless windowed mode;
   in **exclusive fullscreen** the overlay may be hidden (use borderless windowed).
6. **The lights flicker a few times during calibration** — that is the probe, not a fault.
7. **Only five beam groups are handled** (low / high / front aux / roof / front-roof).
   Interior lights, beacons and blinkers are out of scope.
8. **Buses are untested** — same mechanism, but not verified.
9. **Multiplayer carries risk** — this edits client memory; servers that validate memory may flag it.

## Reporting problems

Issues are welcome. Please attach:

1. `plugins\ETS2AdaptiveBeam.log` (plugin log — the most useful)
2. `plugins\panel-start.log` (if the panel does not appear)
3. truck type / light setup (stock or modded, which groups are on)
4. multiplayer or single player
5. what happened: not following / crash / no panel / calibration keeps failing …

## Roadmap

| Priority | Item | Notes |
|---|---|---|
| **High** | **Data-driven identification (next version)** | Stop using the visual probe. Read the link from memory (beam group → vehicle object, or match the player's world position) so calibration becomes instant and permanent. An **F10 diagnostic dump** is already built in for this work. |
| High | Cache calibration | Store the recognised signature (range sequence, relative offsets) in the ini and reuse it on the next launch |
| Medium | Follow light switching automatically | Detect a big brightness change (lights toggled) and run an incremental merge calibration — no F9 needed |
| Medium | Calibration robustness | Multi-frame median, resolution-aware ROI, better resistance to rain/traffic |
| Medium | Multi-version support | Auto-detect offsets for 1.61 / 1.63 etc. |
| Low | Real in-game UI | Hook D3D11 `Present` and draw the UI ourselves (ImGui style) |
| Low | Bus verification + more languages | |

## License

MIT, see [LICENSE](LICENSE).
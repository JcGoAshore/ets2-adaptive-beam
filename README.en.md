# ETS2 Adaptive Beam  `v1.1.0`

**English** | [中文](README.md)

> Adaptive headlights for Euro Truck Simulator 2 1.62: your low beam, high beam and roof spotlights sweep with the steering wheel, lighting up the inside of a corner before you get there.
>
> Ships as a game plugin DLL (`bin/win_x64/plugins`) that the game loads on startup — **no administrator rights, no background window, no console.**

```
steering wheel  ←  SCSTelemetry shared memory (offset 0x3BC)  →  plugin  →  beam yaw written to memory  →  light sweeps
```

## Preview

| Steering centred | Steering full left |
|---|---|
| ![center](docs/shots/center.jpg) | ![left](docs/shots/left.jpg) |

Measured in game (steering only, camera untouched): steering `+0.973 → −0.814` produced a monotonic shift of the lit-area centroid from `0.573 → 0.458`.

## Install

### Option A — settings panel (recommended)

1. Run `panel/BeamPanel.exe`
2. Make sure **Plugin folder** points to `...\Euro Truck Simulator 2\bin\win_x64\plugins`
   (it auto-detects via the Steam registry and `libraryfolders.vdf`; use *Browse* otherwise)
3. Click **Install / Update plugin**

### Option B — manual

Copy `plugin/ETS2AdaptiveBeam.dll` into:

```
<game folder>\bin\win_x64\plugins\
```

> Uninstall: delete that DLL. The game returns to stock behaviour.

## Usage

1. Start the game — the plugin loads automatically
2. Load your save → **start the engine** → **turn on low beams**
3. **Stop the truck and keep the wheel centred** for 10–40 s
   - The headlights will flicker a few times: the plugin is testing which beam units belong to your truck
   - If the scene is moving it bails out on purpose (`scene is moving, will retry`) and never writes blindly
   - On success the log shows `calibrate: unit idx N delta=... (median ...)` then `calibrate: using 1~2 unit(s)`
4. Steer — the beams follow

| Hotkey | Action |
|---|---|
| **F6** | show / hide the in-game settings overlay (default F6, configurable; Esc also hides) |
| **F8** | enable / disable following (configurable) |
| **F9** | re-calibrate (after changing truck, save or switching to a bus) |

> Calibration is required once per game launch: the memory addresses change every time the game starts.
> Success/failure and on/off events pop up a toast at the bottom of the screen; failures say why
> (no lights found / scene moving / not in the truck yet).

## Calibration — read this first (it matters)

The plugin is **enabled by default**: it works as soon as the game starts, no manual switch needed.
With the lights off it simply stays idle and follows immediately once you turn them on.

Calibration finds the beam units **that belong to your truck**. A truck can have several units:
the main head-light unit (low / high / front aux / roof / front-roof) plus one unit per aftermarket
light set. The plugin nudges one unit at a time and watches the screen, so **only the lights that are
switched on at that moment can be recognised**.

### 1. First calibration: turn every light on

```
get in the truck -> start the engine -> low beam + high beam + roof spots on
-> stop, keep the wheel still -> wait 15-20 s
```

A "calibration succeeded" toast appears. Every light set is now known.

### 2. What if one light type does not follow?

Turn that light on (the others may be off), then click **Recalibrate** in the panel, or press **F9** in game.

> Recalibration **merges**: newly found units are **added** to the list, previously recognised units are
> **kept**. You can press F9 repeatedly, one light type at a time, until everything follows.

### 3. When do you need to recalibrate

- changed truck, changed save, switched to a bus
- installed a new aftermarket light
- after a game update
- whenever a specific light stops following

### 4. Notes

- Calibrate while **stopped and the scene is still**; while driving, rain or traffic keep changing the
  picture and the plugin deliberately gives up and retries later (log: `scene is moving`)
- **Every game launch needs one calibration** (the memory addresses change each time)
- Failures pop up a toast that tells you why: no lights / scene moving / not in the truck yet

## Hotkeys

| Hotkey | Action |
|---|---|
| **F6** | show / hide the in-game settings overlay (default, configurable) |
| **F8** | enable / disable following (configurable) |
| **F9** | recalibrate (merge mode — use it after changing truck or adding lights) |

## Configuration

`ETS2AdaptiveBeam.ini` next to the DLL. **Saved changes apply within about a second, no restart needed:**

```ini
[beam]
maxyaw=25.0      ; maximum beam deflection at full lock, 18–30 is a good range
smooth=0.30      ; smoothing, lower = snappier, higher = softer (0.05–1.0)
enabled=1        ; master switch
hotkey=119       ; F8
recalhotkey=120  ; F9
dryrun=0         ; 1 = read-only: scan and log, never write memory
groups=11111     ; low / high / front aux / roof / front-roof; 0 = that group does not follow
recalnow=0       ; panel sets it to 1 to request a re-calibration, the plugin clears it
steer_offset=956 ; offset of the steering float inside SCSTelemetry (written by "Steering calibration")
panel=           ; path to the panel exe, launched automatically when the game starts
```

> Different `scs-telemetry` builds may use a different shared-memory layout. If the beams never move,
> press **Steering calibration** in the panel (hold full left 4 s, then full right 4 s) — it re-detects
> the offset and updates `steer_offset`.

## Settings panel

`panel/BeamPanel.exe`:

- **In-game overlay on hotkey** (default F6, configurable): the panel only appears when you press it
- deflection / smoothing sliders, hotkey recording (press the key to bind)
- **Steering calibration**: auto-detects the steering field offset (works with any scs-telemetry build)
- **Test toast**: verifies that the notification overlay works
- read-only test mode, one-click re-calibration, live log, install/uninstall
- exits with the game, single instance

## How it works (all values verified on the live game)

1. ETS2 1.62 has **no** adaptive-headlight support. `accessory_head_lights_data` only stores static Euler angles that are read once when the truck spawns.
2. Head-light records are found by the float fingerprint `(range, 65.0, 2.0)`; the record base is `hit − 0x60`.
3. Layout inside a group: `+0x20` left-beam Euler angles, `+0x2C` right-beam Euler angles, `+0x38` specular colour, `+0x44` colour ÷ 4, `+0x60` range / angle / aspect. Groups are `0xB8` apart, five groups per unit (low, high, front aux, roof, front-roof).
4. Writing `+0x24` (yaw) changes the beam in real time: a 40° nudge moved the lit-area centroid by −0.117 and restoring brought it back exactly. Always write `base + offset`; `current += offset` accumulates every frame.
5. Steering comes from the `SCSTelemetry` shared memory (written by `scs-telemetry.dll`), offset **`0x3BC`** (`0x3CC` is a duplicate), float, `±1.0` at full lock. **Device independent** — keyboard, wheel or gamepad all produce the same value, so the plugin never touches input devices.

More detail, including the reverse-engineering pitfalls, in [docs/technical-notes.md](docs/technical-notes.md) (Chinese).

## Build

Requires Visual Studio 2019/2022 with the C++ desktop workload, and .NET Framework 4.x:

```bat
build\build_plugin.bat    :: -> plugin\ETS2AdaptiveBeam.dll
build\build_panel.bat     :: -> panel\BeamPanel.exe
```

## Troubleshooting

| Symptom | Fix |
|---|---|
| Beams do not follow | Check `plugins\ETS2AdaptiveBeam.log` for `using N unit(s)`. If missing, stop, turn low beams on and wait for calibration, or click *Recalibrate* in the panel |
| Wrong truck picked (AI lights sweep too) | Calibrate while the scene is static; `median` in the log must be far below `delta` |
| Game crashes | Delete `plugins\ETS2AdaptiveBeam.dll`, everything is back to stock |
| Stopped working after a game update | The memory layout may have changed and needs re-discovery, see technical notes |

## Compatibility and risk

- Target build: **ETS2 1.62.3.x (64-bit)**. Other versions may use different offsets.
- Multiplayer (HaulMP and similar): this modifies client memory. If the server validates memory or behaviour you may be flagged — **use at your own risk**.
- Not for commercial redistribution or for bypassing paid content. Not affiliated with SCS Software.

## Repository layout

```
plugin/   compiled plugin DLL
panel/    settings panel executable
src/      sources (C++ plugin, C# panel)
build/    build scripts
tools/    reverse-engineering helpers (memory diffing, signature scan, shared memory sampling)
docs/     technical notes and screenshots
legacy/   data-mod fallback (does not steer, offline only)
```

## License

MIT, see [LICENSE](LICENSE).
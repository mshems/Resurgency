# Resurgency

An original tactical FPS prototype with its own maps, weapons, art and audio. Its movement aims for the weighty, Source-like feel of Insurgency (2014).

This is milestone 1, the feel lab: a grey-box yard, the full movement set and one rifle.

## Play

**Windows:** unzip the build and run `Resurgency.exe`. Windows may warn that the program is unsigned; choose More info, then Run anyway.

**From source:** install [Godot 4.8 (.NET)](https://godotengine.org/download) and the .NET 10 SDK, open `game/project.godot`, and press F5.

| Key | Action | Key | Action |
| --- | --- | --- | --- |
| W A S D | Move | Mouse | Look |
| Shift | Sprint | Right button | Aim (hold) |
| C or Ctrl | Crouch | Left button | Fire |
| Z | Prone | R | Reload |
| Q / E | Lean (hold) | T | Back to start |
| Space | Jump | F1 | Timings and stats |

## Tune

Edit and save any file in `config` (`game/config` in the source). The running game picks it up within a second. If a file has a mistake, the game keeps the last good values and shows the file and line.

- `movement/infantry.json`: speeds, acceleration, friction, stances, lean, stamina, weight
- `base/` and `weapons/`: rifle handling. A weapon lists what it `extends` and only what it changes.
- `attachments/`: changes to weapon stats, applied as every `set`, then `add`, then `mul`
- `loadouts/rifleman.json`: what you carry. Add attachment ids here to try them.

All movement numbers are starting guesses until they are measured against recordings of the reference game.

## Code

- `sim/`: movement, gun handling, projectiles and config loading. Plain .NET with no engine code, so a Linux server can run it.
- `game/`: the Godot project that reads input, answers collision questions and draws.
- `tests/`: tests for `sim/`.

```sh
dotnet test tests                                                 # rules and config
godot --headless --path game --fixed-fps 60 -- --selftest         # plays the course in the engine
./build.sh windows                                                # makes build/Resurgency-windows.zip
```

On a fresh clone, run `godot --headless --path game --import` and `dotnet build game` once before the self-test.

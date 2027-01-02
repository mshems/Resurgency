# Resurgency

An original tactical FPS prototype with its own maps, weapons, art and audio. Its movement aims for the weighty, Source-like feel of Insurgency (2014).

Built so far: movement, online play, gunplay, loadouts, co-op rounds against bots, and rounds between two sides with bots on both. Maps, people and rifles are drawn in a dusty, sun-bleached style, by day or at dusk.

## Play

**Windows:** unzip the build and run `Resurgency.exe`. Windows may warn that the program is unsigned; choose More info, then Run anyway.

**Mac** (macOS 14 or newer, Apple silicon or Intel): unzip the build and move `Resurgency.app` to Applications. It is not signed with an Apple developer account, so macOS stops it the first time: open it once, then go to System Settings, Privacy & Security, and choose Open Anyway. Crouch with C, since Ctrl with a click counts as the right button.

**Alone:** pick a match and choose Play alone. *Depot assault* and *Market assault* are rounds against bots: stand inside the ring at each of the three points until it is taken. Each round starts with a short countdown and ends with the scores, where number keys vote for the next match and for how good the bots are. Magazines are limited: a partly used one goes back in the pouch, and taking a point fills everything up again. *Depot skirmish* and *Market skirmish* are rounds between two sides over the same three points: hold all of them, or outlast the other side. The middle point has to be held before the far one can be taken, the fallen come back together in waves, and bots fill every place that players do not take. In the test yard, the COVER lane shows what each material stops, and the ARMOR lane has a dummy for each armor level.

**With friends:** one person runs the server or chooses Host from this PC. Everyone else types that address, and the password if there is one, and chooses Join server. All copies must be able to play together; the menu shows which version yours is (see [Versions](#versions)).

**Look and frame rate:** the menu has *Look* (Day, Dusk, or the plain test boxes) and *Picture quality*. Both can be changed in the middle of a match. Low quality leaves out haze and bounced light and simplifies distant shapes. F1 shows the frame rate. The look never changes what stops a round. On a graphics card without Vulkan or Direct3D 12 support the game falls back to a simpler renderer by itself.

**From source:** install [Godot 4.8 (.NET)](https://godotengine.org/download) and the .NET 10 SDK, open `game/project.godot`, and press F5.

| Key | Action | Key | Action |
| --- | --- | --- | --- |
| W A S D | Move | Mouse | Look |
| Shift | Sprint | Right button | Aim (hold) |
| C or Ctrl | Crouch | Left button | Fire |
| Z | Prone | R | Reload |
| Q / E | Lean (hold) | T | Redeploy |
| Space | Jump; at a low wall, go over it | F1 | Timings, stats and bullet trails (F2: trails only; F3: look down on the bots, in a game this PC runs) |
| 1 / 2 or wheel | Primary or sidearm | Tab | Scores |
| G / F | Hold a frag or smoke, let go to throw (with aim: a short toss) | | |
| L | Loadout screen | Esc | Menu |
| J | Change sides (skirmish) | | |
| Y or Enter / U | Chat with everyone / your team | Left button while down | Watch the next teammate |

## Run a server on Linux

Unpack `Resurgency-<version>-server-linux.tar.gz` on any 64-bit Linux machine. Nothing else needs installing.

```sh
RESURGENCY_PASSWORD=pick-one ./resurgency-server --port 7777
```

Open UDP port 7777 in the machine's firewall, and forward it on the router if the server is at home. `resurgency.service` is a ready-made systemd unit with setup steps inside. Add `--match depot`, `--match market`, `--match harbor` or `--match district` for a co-op round against bots, `--match market_holdout`, `--match harbor_holdout` or `--match district_holdout` to defend one place against waves of them, `--match market_raid` `--match depot_raid`, `--match harbor_raid` or `--match district_raid` to destroy their supplies with a grenade or a charge, or `--match depot_skirmish`, `--match market_skirmish` or `--match harbor_skirmish` for two sides; without it the server runs the test yard. After each round the players vote on the next one and on the bot difficulty, so the server does not need a restart to change maps. `--level hard` sets how good the bots are (easy, regular, hard or veteran), `--bots 32` keeps that many alive at once whatever the match says (in a skirmish, that many people in all, half on each side), `--team 4` makes the players' side of a co-op round four strong with bots in the empty places, and `--report` says every ten seconds how busy the server is. `--help` lists the options.

The server's `config` folder decides everything for everyone who joins: movement, weapons, ammo, armor and spawn points. Edits apply to a running match.

## Tune

Edit and save any file in `config` (`game/config` in the source). The running game picks it up within a second. If a file has a mistake, the game keeps the last good values and shows the file and line.

- `movement/infantry.json`: speeds, acceleration, friction, stances, lean, stamina, weight
- `base/` and `weapons/`: weapon handling. A weapon lists what it `extends` and only what it changes. `sidearm` puts it in the second slot, `slots` says what can be fitted, and `look` shapes the placeholder model.
- `attachments/`: what each part `fits`, and its changes to weapon stats, applied as every `set`, then `add`, then `mul`
- `ammo/`: speed, drag, penetration and damage
- `armor_pieces/`: single items such as a vest or helmet: which body parts it `covers`, its rating and its weight
- `armor/`: a named set of pieces. A new variant is one new file; it appears on the loadout screen and shows on the body.
- `grenades/`: throw speeds, fuse, bounce, blast and smoke. Anything with a `blast`, a `smoke` or both is a grenade.
- `materials/`, `body/human.json`: what cover stops, and how much each part of the body hurts (head, chest, stomach, pelvis, shoulders, arms, legs)
- `sound/mix.json`: how loud each sound is, how far it carries, how walls, echo and close blasts change it, and how many can play at once. Everyone on a server hears that server's mix; the volume slider in the menu is each player's own.
- `loadouts/`: ready-made kits. A new file here appears on the loadout screen.
- `maps/`: a map as a list of boxes, each with a material. Server and players build the same one from it. The game dresses each box by its material and size, so a new map needs no art of its own.
- `bots/`: how well bots see, hear, turn and aim, how bold they are, and how they work together
- `match/depot.json`, `match/market.json`, `match/harbor.json`, `match/district.json`: the co-op rounds: points, time limit, respawns, how many bots per player, and how long the countdown and results last. `counter_*` sets whether, when and in what numbers the bots come back for a point they have lost, and `team_size` puts bots on the players' side In a lost fight the defenders fall back to the next point; `fall_back_share` in `bots/regular.json` sets how few must be left, and 0 turns it off. `gather_s` in the same file is how long attackers gather on different sides of a held point before going in together, and 0 sends each straight in.
- `match/market_raid.json`, `match/depot_raid.json`, `match/harbor_raid.json`, `match/district_raid.json`: co-op raids: where the crates of supplies stand, how near a frag must go off (`blast_m`) and how long a charge takes (`take_s`)
- `match/market_holdout.json`, `match/harbor_holdout.json`, `match/district_holdout.json`: co-op defence of one place: how many waves, how fast they grow, and the quiet before each
- `match/depot_skirmish.json`, `match/market_skirmish.json`, `match/harbor_skirmish.json`: the rounds between two sides: how many a side, waves, who holds which point at the start, and what each side is called and wears
- `pellets` and `pellet_spread_deg` in an ammo file: how many projectiles a shot sends out and how far they spread
- `spare_magazines` and `magazine_kg` in a weapon, `magazines` in a loadout: how much ammunition is carried and what it weighs
- `bots/regular.json` and the other levels beside it: how well bots see, aim and work together. A new file with a `level` number joins the list of difficulties
- `body/human.json`: health, damage by body part, and how much near misses unsettle people (`suppression`)
- `match/yard.json`: respawn time, spawn points, practice dummies, and whether players may build their own kits (`custom_from`)

A new weapon, part or round needs only a file, and the loadout screen offers it by itself. On that screen, point at a number to see which files set it.

All movement numbers are starting guesses until they are measured against recordings of the reference game.

## Art

Places, weapons and gear are made by code in this repository: `game/scripts/look` builds the shapes and `python3 tools/make_textures.py game/look` draws the textures (needs numpy, scipy and pillow). Bodies, faces and clothes start from [MakeHuman](https://static.makehumancommunity.org/about/license.html)'s core assets, which are in the public domain (CC0). `tools/make_people.py` fits them to the hit boxes in `sim/Hitbox.cs` and writes `people.bin`, the four faces and the cloth folds. Its first lines say where the source files come from. The way people move is recorded from real people. Walking, running, sprinting and crouching in every direction, standing, kneeling and jumping on the spot come from [Mixamo](https://www.mixamo.com)'s Rifle 8-Way Locomotion Pack, recorded with a rifle in the hands. Adobe lets its clips be used in games but not passed on as clips, so the files themselves are not in this repository: download the pack as FBX and read it with `tools/read_fbx.gd`. Sprinting straight ahead is one stride of a recording bought for this project, read with `tools/read_bvh.py`, and is not here as a clip either. Starts, stops, turns and jumps on the move are from about 125 recordings in the [Carnegie Mellon motion capture database](https://mocap.cs.cmu.edu), which may be used in games that are sold but not sold on as data. The data used in this project was obtained from mocap.cs.cmu.edu; the database was created with funding from NSF EIA-0196217. `tools/make_moves.py` turns them into `sim/moves.bin`. While someone moves, `Walker` in `sim/Steps.cs` keeps finding the recorded moment that fits best and holds feet on the ground where they were put down; `sim/Hitbox.cs` uses the result for both drawing and hits. To watch one person close up, run `godot --path game -- --gallery --look day --low --bare --moves follow` (or `followside`, `followlow`, `followturn`, `followhands`, `followprone`, `followvault`, and `falls1` to `falls4` for people going down). `handling` films a player's own view through drawing, aiming, firing, reloading, running and switching, and `--hands --out /tmp/shots` takes stills of it. `--guns --out /tmp/shots` draws every weapon side by side; `make` under a weapon's `look` says which family it is shaped like. Somebody hit in the body goes down as one of six recorded people from the same pack did, which `tools/make_falls.py` turns into `game/falls.bin`. `game/scripts/Ragdoll.cs` turns the body into solid pieces with human weights and joints and pulls them along the recording until it is on the ground, so walls and crates still stop it, and then it is limp. Shot in the head, it just drops. A time of day is one entry in `Style.Hours`. To compare looks in the same posed scenes, run `godot --path game -- --gallery --look dusk --out /tmp/shots`; `--look day --low` starts the game itself that way.

The first-person pistol reload is an animator's clip from [Quaternius's Universal Animation Library](https://quaternius.com/packs/universalanimationlibrary.html) (CC0). `tools/make_clips.py` turns such clips into `game/look/clips.bin`, and `GunView` fits them to the weapon. Film it with `--moves handling --sidearm`.

The district, the largest map, is made from photographs. `python3 tools/make_district.py game/config/maps/district.json` lays it out: each box says what it is (`look`), and `props` are things nobody can bump into. `game/scripts/look/District.cs` draws it from that, with models from `Props.cs` and `Vehicles.cs`, and `Weather.cs` adds wind, dust, smoke, fires and birds. `tools/make_photo_textures.py` makes its surfaces from the "Free urban textures" packs by Scouser on OpenGameArt, all CC0 (public domain): [rendered walls](https://opengameart.org/content/free-urban-textures-rendered-walls), [brick and stone 1](https://opengameart.org/content/free-urban-textures-walls-brick-stone-part-1) and [2](https://opengameart.org/content/free-urban-textures-walls-brick-stone-part-2), [ground](https://opengameart.org/content/free-urban-textures-ground-grass-road-cobbles-snow), [wood](https://opengameart.org/content/free-urban-textures-wood), [metal](https://opengameart.org/content/free-urban-textures-metal-construction-barriers), [doors and gates](https://opengameart.org/content/free-urban-textures-doors-gates), [vents and grates](https://opengameart.org/content/free-urban-textures-fans-vents-grates), [fences](https://opengameart.org/content/free-urban-textures-fences) and [waste](https://opengameart.org/content/free-urban-textures-waste-refuse-scrap), and [lost places](https://opengameart.org/content/lost-places-textures). How much daylight reaches each room and alley is worked out ahead and kept in `look/district_light.webp`. After changing the map, run `godot --headless --path game -- --bake district`, which takes a few minutes.

## How damage works

1. Muzzle speed = ammo reference speed, adjusted for barrel length. Drag slows the round in flight.
2. Penetration = ammo penetration x (speed / reference speed) squared.
3. A barrier with a rating below that lets the round through at speed x sqrt(1 - rating / penetration). Otherwise it stops. Walls, armor and bodies all use this rule.
4. Damage = ammo damage x (speed left / reference speed) x body zone multiplier. Armor that stops a round still lets a small blunt hit through.

## Versions

Builds use [semantic versioning](https://semver.org): `major.minor.patch`. The one place to set it is `Directory.Build.props`; the menu, the server and the names of the built files all read it from there.

- **Patch** (0.5.0 to 0.5.1): only fixes, and it still plays with other 0.5 copies.
- **Minor** (0.5.1 to 0.6.0): something new. Until 1.0.0, also anything that stops older copies from joining.
- **Major**: 1.0.0 is the first version called finished. After that, raise it when older copies can no longer join.

Raise it once for each build that is shared, not for each merge, and never share two different builds under one number. Tag the commit a shared build was made from, such as `v0.5.0`. Builds 1 to 4, from before this, count as 0.1.0 to 0.4.0.

`Protocol.Version` in `net/Protocol.cs` is separate: a plain counter, raised with every change to what the game and server send or must agree on. Only copies with the same one can play together, so if it has gone up since the last shared build, the next one is at least a new minor version.

## Code

- `sim/`: movement, gun handling, ballistics, hit zones and config loading. Plain .NET with no engine code.
- `net/`: server and client networking, also engine-free. Clients are trusted: each moves itself and reports its own hits.
- `server/`: the Linux server program.
- `game/`: the Godot project that reads input, answers collision questions and draws.
- `tests/`: tests for `sim/`.
- `game/sounds/`: every sound, made from scratch by `tools/make_sounds.py` (needs Python with numpy and scipy, and ffmpeg). The gun sounds that start with `real_` are made by `tools/make_recorded_guns.py` from [The Free Firearm Sound Library](https://opengameart.org/content/the-free-firearm-sound-library) by Ben Jaszczak, Brian Nelson, Kevin Heras and Matthew Nanney (CC0, public domain). The other `real_` files are made by `tools/make_recorded_sounds.py` from CC0 recordings on OpenGameArt by [Fantozzi](https://opengameart.org/content/fantozzis-footsteps-grasssand-stone), [rubberduck](https://opengameart.org/content/75-cc0-breaking-falling-hit-sfx) (also [these](https://opengameart.org/content/100-cc0-sfx)), [qubodup](https://opengameart.org/content/impact), BMacZero ([metal](https://opengameart.org/content/metal-impact-sounds), [reloads](https://opengameart.org/content/gun-reload-sound-effects)), [SpringySpringo](https://opengameart.org/content/gun-reload-sounds), [zer0_sol](https://opengameart.org/content/handgun-reload-sound-effect), [LFA](https://opengameart.org/content/equipment-clicks-iii) and [Ogrebane](https://opengameart.org/content/wood-and-metal-sound-effects-volume-2), and on Freesound by wyskoj ([1](https://freesound.org/s/530162/), [2](https://freesound.org/s/530163/)), [modusmogulus](https://freesound.org/s/734099/), [felix.blume](https://freesound.org/s/251401/), [Evan Cruder](https://freesound.org/s/160798/), [Ohrwurm](https://freesound.org/s/97896/), areniporgen ([1](https://freesound.org/s/828790/), [2](https://freesound.org/s/827945/), [3](https://freesound.org/s/737570/)), [Clutvh](https://freesound.org/s/627087/) and [Biro2131](https://freesound.org/s/867604/). In `sound/mix.json`, `recorded` under `shots` switches loud shots between recordings and made-up sounds, and `recorded` at the top does the same for everything else. To use a recording instead, save it over a file under the same name. The game picks one of `name_1`, `name_2` and so on each time, so files can be added or removed.

```sh
./check.sh             # every test, the scripted course, a two-player match at 100 ms delay with 2% loss, a whole co-op round, and a skirmish with 32 people
./build.sh windows     # makes build/Resurgency-<version>-windows.zip
./build.sh mac         # makes build/Resurgency-<version>-mac.zip
./build.sh server      # makes build/Resurgency-<version>-server-linux.tar.gz
```

# War of the Ring Reforged – Mac build

<p align="center">
  <img src="docs/screenshots/main-menu.jpg" alt="The main menu over the Barad-dûr scene and its orc army" width="100%">
</p>

**The Lord of the Rings: War of the Ring** (2003), the real-time strategy game, running natively on
Apple Silicon Macs. Both campaigns, skirmish against bots and two-player games over a local network.

### [Download for Mac](https://github.com/artyomonline/war-of-the-ring-reforged/releases/latest)

This is a fork of [War of the Ring Reforged](https://github.com/genikaro/war-of-the-ring-reforged)
by genikaro, who rebuilt the game's engine from scratch in Godot. On Windows, look at his
[One Patch](https://github.com/genikaro/war-of-the-ring-mod-manager) for the original game.

Unofficial, non-commercial fan project. It contains no game content and needs your own legally
obtained copy of the original – see [NOTICE.md](NOTICE.md).

## What this fork adds

- **Mac build** for Apple Silicon, no Windows or emulator needed to play.
- **Good and Evil campaigns** (11 and 10 missions) with tutorials, run by the original's own mission
  scripts. See [docs/CAMPAIGN.md](docs/CAMPAIGN.md).
- **Two players on one network**, against each other or together against bots. See
  [docs/MULTIPLAYER.md](docs/MULTIPLAYER.md).
- **Closer to the original**: effects, animals, projectiles, squad movement, building and the
  patch 1.01 balance.

## How to play

**You need** a Mac with an Apple chip (M1 or newer), macOS 14 or newer, and the *installed* folder of
the original game. A disc image alone is not enough: the original's installer does not run on macOS,
so install the game on a Windows computer and copy its folder over.

1. [Download](https://github.com/artyomonline/war-of-the-ring-reforged/releases/latest) and unzip
   the archive.
2. Drag the folder `War of the Ring Reforged` into Applications and start the app from there.
3. If macOS blocks it: System Settings > Privacy & Security > **Open Anyway**. The app is not signed
   with an Apple developer account. More help is in [docs/MAC.md](docs/MAC.md).
4. On the first start, choose the original game's folder: the one with `Archives` and `Database`. The
   campaigns also need its `Scripts` and `Movies`.

The controls are in the `README.txt` inside the archive.

## What to expect

- Every campaign mission starts and runs its opening minutes in an automatic test, but not every
  mission has been played by hand to the end.
- Played on two M4 MacBooks. Not tried on other Apple chips.
- No internet play, only a local network. The Windows build of this fork has not been tested.

Built with Claude: around 50 hours of coding and testing.

## Screenshots

<table>
  <tr>
    <td width="50%"><img src="docs/screenshots/skirmish-base.jpg" alt="A Good base on Bilbo's Bluffs eight minutes into a bot match, with the observer's unit tab"><br>
      <sub>Bilbo's Bluffs, eight minutes into a match between two bots, watched as an observer.</sub></td>
    <td width="50%"><img src="docs/screenshots/evil-base.jpg" alt="An Evil base on corrupted ground with a Goblin Worker selected"><br>
      <sub>An Evil base on the ground its War Posts corrupt, with the Evil console.</sub></td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/good-base.jpg" alt="A Good base with the Citadel and a Human Worker selected"><br>
      <sub>The Good side's Citadel and buildings, a worker selected.</sub></td>
    <td><img src="docs/screenshots/evil-skirmish.jpg" alt="Playing Evil on Bilbo's Bluffs: the base on corrupted ground, a Goblin Hovel selected"><br>
      <sub>Playing Evil on Bilbo's Bluffs: the corruption spreads under the base.</sub></td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/battle.jpg" alt="Two armies of 150 soldiers clashing in the Sandbox"><br>
      <sub>300 soldiers in one melee: the stress benchmark in the Sandbox.</sub></td>
    <td><img src="docs/screenshots/skirmish-setup.jpg" alt="The skirmish setup screen with the map list, slots and bot card"><br>
      <sub>Skirmish setup: the install's 33 maps, bots with difficulty, style and traits.</sub></td>
  </tr>
</table>

The pictures come from the original project. Every one is the engine running with the owner's copy of the game; the art is the
original's, read from the install as the game plays.

## Debug mode

Debug mode unlocks the testing tools. Start the game with `-Debug`; on Windows:

```powershell
.\WarOfTheRingReforged.exe -Debug
```

In debug mode:

- The main menu has a **Sandbox**, a test map where you command both sides (**Tab** switches
  between them).
- The top-right corner shows the build number, date and FPS.
- **F4**, or the **Debug · F4** button at the top right, opens the debug tools. Opening them does
  not pause the game:
  - **Pause** and **Step one tick** (50 ms) to go through the simulation tick by tick.
  - **Restart encounter**, and **Skirmish setup** to go back to the setup screen with the same
    choices.
  - **Show unit current action**: the selected unit's current order, shown beside its portrait.
  - **Cheats**: +1000 food and ore and +10 Fate, instant building and training, and **Reveal
    map** (the bots still know only what they have seen).

**F10** hides or shows the whole interface, in any mode, which is handy for screenshots.

## Building from source

For a Mac build see [docs/MAC.md](docs/MAC.md#build). On Windows:

You need Windows, [Godot 4.7.2 .NET](https://godotengine.org/download/windows/) and the .NET 10
SDK. Python 3.13 with Pillow and NumPy is only needed for the format tools in `tools/`.

Run the game from source (the main menu; `-Launcher` opens the launcher instead, `-Debug` starts
in debug mode and `-DebugMenu` also opens the debug tools). A run from source starts muted;
`-Unmuted` turns the sound on:

```powershell
./prototype/run.ps1 -Install "C:/Games/War of the Ring"
```

Build `WarOfTheRingReforged.exe` into `build/`. The first time, `-DownloadTemplates` also fetches
Godot's export templates (about 1.2 GB); `-Release` packs the release zip into `build/release/`:

```powershell
./prototype/export.ps1 -DownloadTemplates
./prototype/export.ps1 -Release
```

Run the checks (the simulation checks need no install):

```powershell
dotnet run --project tests/simulation -c Release
dotnet run --project tests/formats -c Release -- --install "C:/Games/War of the Ring"
./prototype/run.ps1 -SkirmishSmoke
python -m pytest tools
```

Every switch, smoke and capture is described in [docs/README.md](docs/README.md#run).

## Repository layout

| Path | Contents |
| --- | --- |
| `prototype/` | Godot 4 C# project: simulation core, rendering, HUD, launcher, readers for the original formats (`Formats/`), the builders that make the game's rules, models, pictures, audio and maps from the install in memory (`Install/`), `run.ps1`, `export.ps1` |
| `tools/` | Python and JavaScript readers and analysis for the original game's formats: the reference the C# is checked against |
| `tests/` | C# simulation, movement, combat and repeatability checks, and checks that the C# readers equal the Python ones |
| `docs/` | All project documentation, starting with [docs/README.md](docs/README.md) |
| `LICENSE`, `NOTICE.md` | GPL-3.0-or-later, and what it does and does not cover |

## Documentation

Everything is in [`docs/`](docs/): the [build log, setup and controls](docs/README.md), the
[roadmap](docs/ROADMAP.md), the [asset tools](docs/TOOLS.md) with their format notes
(`docs/NOTES-*.md`), and one document per system — [skirmish](docs/SKIRMISH.md),
[combat](docs/COMBAT.md), [commands](docs/COMMANDS.md), [movement](docs/MOVEMENT.md),
[abilities](docs/ABILITIES.md), [menus](docs/MENUS.md), [localization](docs/LOCALIZATION.md),
[performance](docs/PERFORMANCE.md) and the rest. Some documents mention the author's
original-game research notes; those stay local and are not part of the repository.

## Contributing

Pull requests are welcome, here or in the
[original project](https://github.com/genikaro/war-of-the-ring-reforged). Contributions are accepted
under the project's license, GPL-3.0-or-later.

## License

GNU General Public License v3.0 or later, for the code and documentation written for this
project. See [LICENSE](LICENSE) and, for the original game's content and marks,
[NOTICE.md](NOTICE.md).

# The campaigns

Both campaigns and their tutorials run by the original's own mission scripts, read from the player's install.

- `Simulation/Missions/MissionCpu.cs` interprets the 32-bit code of `Scripts/*.dll` in its own memory. A script reaches nothing
  but that memory and the named functions its host answers, so it needs neither Windows nor `Rings.exe`, and a mission replays exactly.
- `Simulation/Missions/MissionRuntime*.cs` answers those functions: units, objectives, regions, timers, scenes, opponents.
- `Install/PackMap.Campaign.cs` reads what only missions use from the maps: waypoints, cameras and flights, roadblocks, alliances.
- `Main.Campaign*.cs`, `Main.MissionScreen.cs`, `Main.MissionThings.cs`: the map of Middle-earth, briefings, scenes, things that break.
- Saves keep the orders and play them again; `MatchSave.CurrentRevision` rises whenever a rule changes.

Checks: `-- --mission-smoke --mission-auto --map=<mission> --until=<seconds>` lets a test player go through a mission. All 20 missions
beside the Helm's Deep bonus run for their first minutes without errors; not every one was played by hand to its end.
The Insane difficulty is not in the original.

# Two players on one network

Lockstep: both computers run the same deterministic simulation and exchange only orders. Host: Multiplayer > Create Game;
guest: picks it from the list, or types the host's address.

- `Net/Lockstep.cs` holds a tick until both sides' orders for it are in, and compares a digest of the state.
- `Net/NetFinder.cs` finds games by broadcast, `Net/NetLink.cs` is the TCP connection, `Net/NetSession.cs` the lobby.
- `NetSession.Version` must be equal on both sides. Raise it with every change of the simulation.
- Pause, speed (1x, 2x, 4x) and chat are shared. macOS asks for access to the local network once.

Played between two Macs on one Wi-Fi. Not tried: Windows against Mac, more than two people. There is no internet play.

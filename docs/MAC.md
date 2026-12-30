# The game on a Mac

Apple Silicon (M1 or newer), macOS 14 or newer. Played on two M4 MacBooks; not tried on Intel Macs, nor on other Apple chips.

## Install

1. Unzip the archive and drag the folder `War of the Ring Reforged` into Applications.
2. Start the app from there, not from Downloads.
3. Copy `AIPlayers`, `Archives`, `Database` and `Scripts` from the original's first disc (Install) into one folder on the
   Mac. They lie on the disc unpacked, so the original's installer, which does not run on macOS, is not needed. Neither is
   the second disc (Play). An installed copy from a Windows computer works too.
4. On the first start, choose that folder. If it is named `War of the Ring Data` and lies beside the app, it is found
   without asking.

Checked with the English US discs. The films before the first missions are left out: Godot cannot play the original's
Bink video.

## If macOS blocks it

The app has no Apple developer signature, so each downloaded copy has to be allowed once.

- **"Apple could not verify…"**: close the warning, open System Settings > Privacy & Security, press **Open Anyway**.
- **"The app is damaged"**, or no such button: quit it, then in Terminal

  ```sh
  xattr -dr com.apple.quarantine "/Applications/War of the Ring Reforged/War of the Ring Reforged.app"
  codesign --force --deep --sign - "/Applications/War of the Ring Reforged/War of the Ring Reforged.app"
  ```

- **The icon only bounces in the Dock**, even after that: restart the Mac. It happened on a computer that had not been
  restarted for seven weeks; the game had not begun to run, and it opened at once after the restart.

## Build

Godot 4.7.2 .NET with its export templates and the .NET 10 SDK, on macOS or Linux:

```sh
godot --headless --path prototype --export-release macOS build/reforged-mac.zip
```

An export made on Linux has to be signed again on a Mac with the `codesign` line above.

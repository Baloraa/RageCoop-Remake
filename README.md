# RageCoop Remake v3.2.0

Friend-to-friend co-op launcher for GTA V Legacy. In-game sync uses **RageCoop**
(RAGECOOP-V "Legacy" 1.5.12.15); mod delivery and server management keep all
features of the previous **GTACoop Remake** launcher. Black & gold UI; languages:
Turkish, English, Russian.

> The old GTACoop version is preserved on the `legacy-gtacoop` branch.

## Highlights

- **One-click client setup**: Game tab → *Install / update client*. Installs the
  bundled RageCoop client into `scripts\RageCoop\`, the launcher helper script
  (`RageCoop.Remake.Client.dll`, LemonUI) into `scripts\` and ScriptHookVDotNet
  3.7.0-nightly.219 into the game root (existing files are backed up as `.bak`).
- **Auto-connect**: *Connect and play* / *Start my server and join* now joins the
  server automatically when the game loads; pressing F9 → Connect is no longer
  needed. The bundled helper script reads the launcher's request file.
- **In-game F9 menus**: **Teleport to Player** (jump to a player, distance shown;
  takes a free passenger seat if they are driving), **Addon Peds** (switch to the
  server's addon peds, reset to normal model), **Voice Chat** (on/off, Push-to-Talk
  key, incoming voice volume) and **Display** (player names, talking indicator,
  download progress, info HUD) are added to the RageCoop menu.
- **Voice chat**: toggle on the Game tab and My Server tab. In game hold the
  GTA V *Push to Talk* key (GTA V Settings → Keyboard/Mouse) or a custom key.
  A `TALKING` indicator and `[TALKING]` markers show who is speaking.
- **Download HUD**: while server files download, shows file size (KB/MB),
  percent and speed. Optional **Info HUD** shows FPS, speed and coordinates.
- **Addon Peds tab** is always visible in the left menu; it can open the
  AddonPed+ desktop app.
- **RageCoop server**: started from the My Server tab; settings are written to
  `Settings.xml` (port, name, description, game mode, max players, voice,
  weather/time sync, **public list announce**).
- **Server Browser**: live RageCoop master list (`masterserver.ragecoop.com`) with
  players, game mode, version, country/language, description, P2P/ZeroTier note
  and direct connect.
- **Mod support (kept)**:
  - Everything in the server `Addons` folder is downloaded automatically by
    joining players.
  - DLC junction packs, OIV packages, scripts/ASI, Addon Ped+ support.
  - Manifest + SHA-256 verification, progress bar, conflict check.
  - Session mode: server mods are removed automatically after playing (optional).
  - Server backup / restore and removed-file backups.
- **Connection helpers**: short codes (ntfy), RC1 long invite code, Bore relay
  (UDP↔TCP bridge), UPnP, firewall rules, port check, server profiles.
- **Server Mode (VDS)**: server + mod sync server keep running after the launcher
  closes; RAM limit and auto-restart included.
- **Other tabs**: Components (ScriptHookV/SHVDN/OpenIV.asi/RageOpenV), P2P Share,
  HUD Designer, Singleplayer, Logs / Tools (support bundle), About.

## Requirements

- Windows 10/11 x64, .NET 8 Desktop Runtime (launcher).
- **GTA V Legacy** (Enhanced is not supported; ScriptHookVDotNet 3 limit).
- ScriptHookV: `ScriptHookV.dll` and `dinput8.dll` (free, dev-c.com). Can also be
  installed from the Components tab. The launcher starts the game with `-nobattleye`.
- RageCoop.Server targets .NET 6; its runtimeconfig has "LatestMajor", so it also
  runs on .NET 8.

## Quick start

1. Start `RageCoop.Launcher.exe` and select the GTA V folder.
2. On the **Game** tab use *Install / update client* and *Manage components* to
   complete ScriptHookV / SHVDN / OpenIV.asi.
3. On the **My Server** tab set server name, port (default UDP 4499), mode, motd
   and optionally *Announce publicly*; put your mods into the `Addons` folder.
4. Press *Start server and join* (or *Start server* and let friends join from the
   **Servers** tab by short code / RC1 code).
5. When the game opens, the launcher connects to the server automatically
   (address, username and password are written before launch). You can still
   press **F9** for the RageCoop menu: *Teleport to Player*, *Addon Peds*,
   *Voice Chat*, *Display* and *Disconnect* are there. Hold the GTA V
   *Push to Talk* key (or your custom key) to talk when voice chat is enabled.

## How mod delivery works

- The host puts mods into `My Server` → *Open server folders* → `Addons`.
- When a friend joins, the launcher downloads and applies mods from `SyncServer`,
  then starts the game. If *session mode* is on, mods are removed on exit.
- Public RageCoop servers from the browser have no SyncServer, so mod sync is
  skipped and the game starts without mods.

## Known limits

- GTA V Enhanced is not supported.
- In-game menu colors of the RageCoop client are fixed in the official binary.
- Browser-listed public servers do not have mod sync.
- In-game verification was not possible on this machine (no GTA V session opened).

## License

GNU GPL v3 (`LICENSE.md`). Third-party components: `THIRD-PARTY-NOTICES.md`.

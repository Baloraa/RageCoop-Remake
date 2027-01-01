# Changelog

## 3.3.0 — Teleport fixes, hearing other players, 3 new features (2027-01-01)

### Added
- **Teleport to Waypoint** (F9 → Teleport to Player): teleport to the waypoint on the map.
- **Nearest Player** (F9 → Teleport to Player): teleport to the closest player with one click.
- **Push-to-Talk Toggle Mode** (F9 → Voice Chat): press once to start talking and press again to stop, instead of holding the key.

### Fixed
- **Cannot hear other players**: the Voice Chat menu now keeps RageCoop's own `Settings.Voice` flag in sync with the menu switch (RageCoop drops incoming voice packets while that flag is off). The voice playback thread is also restarted automatically if it stops.
- **Teleport does not work in a vehicle**: the player is moved with `SET_PED_COORDS_KEEP_VEHICLE`, so the vehicle and everyone in it move together.
- **Stuck movement after teleporting to some players**: the landing spot is now chosen safely (behind an on-foot player, beside a vehicle with a margin that uses the vehicle size) and the ground height is applied. Tasks and ragdoll are cleared and velocity is set to zero after the move. Teleporting out of another player's vehicle leaves the vehicle first.
- **Stability**: RageCoop settings save result is checked and logged, voice settings are synced once every 1.5 seconds, leaving a vehicle before teleport is retried until it works, and all teleport helpers catch errors instead of breaking the tick.
- Version bumped to 3.3.0.

### Not verified here
- In-game behaviour (teleport, vehicle move, voice playback) could not be run on this machine; GTA V was not started.

## 3.2.0 — Voice stutter fix, menu style, 3 new features (2027-01-01)

### Added
- **F9 → Voice Chat** menu: enable/disable voice chat, choose a custom
  Push-to-Talk key or use the GTA V key, set the incoming voice volume
  (25% steps) and see the voice status.
- **F9 → Display** menu: toggles for **Show Player Names**, **Show Talking
  Indicator**, **Show Download Progress** and the new **Show Info HUD**.
- **Info HUD** (Display → Show Info HUD): shows FPS, speed (km/h) and map
  coordinates in the top-right corner.
- **Download HUD**: while the client downloads server files, shows each file
  name, downloaded/total size (KB/MB), percent and speed; notifies when a
  download finishes.
- **Talking indicator**: shows `TALKING (key)` on screen while you talk and
  `[TALKING]` above other players who are talking. Other players' names are
  drawn above their heads when RageCoop's own name tag is off.
- **Teleport to Player** now shows the distance (m/km) to each player.

### Fixed
- **Stutter when pressing the voice chat key**: recording start/stop now runs
  on a background worker thread, so opening/closing the microphone no longer
  blocks the game frame. RageCoop's own key handler is wrapped so it no longer
  opens the microphone on the game thread and no longer stops recording when
  another key is pressed while talking.
- **Menu style**: Teleport to Player, Addon Peds, Voice Chat and Display menus
  now use the same black banner and orange **RAGECOOP** text as the other
  RageCoop F9 tabs, and follow the *Flip menu* alignment.
- **Stability**: each tick section is protected separately (an error in one
  feature no longer stops the helper script), reflection members are cached
  instead of looked up every frame, the HUD reuses one text object instead of
  creating new ones every frame, and the voice worker stops cleanly when the
  script is unloaded.
- Version bumped to 3.2.0.

### Not verified here
- In-game behaviour (menus, voice stutter, HUD and indicators) could not be run
  on this machine; GTA V was not started.

## 3.1.0 — Auto-connect, in-game menus, voice chat (2026-12-31)

### Added
- **Auto-connect**: "Connect and Play", "Join without Mods" and "Start My Server and Join"
  now make the game join the server automatically after it loads. The launcher
  writes `scripts\RageCoop\Data\RageCoop.Remake.AutoConnect.txt`; the new SHVDN
  helper script `RageCoop.Remake.Client.dll` reads it, closes the RageCoop menu
  and calls the client connection once the game is ready. F9 → Connect is no
  longer required. Requests expire after 15 minutes and are deleted after use.
- **In-game F9 menus** added by `RageCoop.Remake.Client.dll` to the RageCoop menu:
  - **Teleport to Player**: lists online players; teleports next to a player on
    foot, or puts you into the first free passenger seat of a player's vehicle
    (teleports nearby if the vehicle is full; waits briefly if it is not streamed).
  - **Addon Peds**: lists the server's `scripts\RageCoop-addonpeds.json` peds
    (when connected and the server provides addon peds) and can reset to the
    normal model.
- **Voice chat**: let players use RageCoop's built-in voice chat (NAudio +
  GTA V Push-to-Talk key). Toggle on the Game tab (client `Voice`) and on the My
  Server tab (server `UseVoice`, default on); the launcher writes the choice on
  install, launch and connect.
- **Addon Peds tab** is now a permanent left-menu tab (was hidden behind a My
  Server button) and has a button to open the AddonPed+ desktop app.
- Bundled `LemonUI.SHVDN3.dll` (from the RageCoop installer resources) is copied
  to `scripts\` by the client installer.
- AddonPed+ script also reads the old `GTACoop-peds.txt` file name.

### Fixed
- Joining from the Server Browser or server list now installs/updates the RageCoop
  client, helper script and SHVDN before connecting, so auto-connect and the
  in-game menus are present.
- Master-list servers pass their public key to the auto-connect request, so
  password-protected public servers do not show the direct-connect warning popup.
- My Server `UseVoice` is now taken from the server settings instead of being
  hardcoded on.
- RageCoop Remake version bumped to 3.1.0.

### Not verified here
- In-game behaviour (automatic connect, Teleport to Player, Addon Peds menu,
  voice chat) could not be run on this machine; GTA V was not started.

## 3.0.0 — RageCoop Remake (2026-12-31)

### Changed
- Project fully moved to **RageCoop** as the in-game backend:
  - The **RageCoop client** (RAGECOOP-V "Legacy" 1.5.12.15, MIT) and **ScriptHookVDotNet
    3.7.0-nightly.219** are bundled and installed by the launcher.
  - The launcher starts **RageCoop.Server.exe** with a generated `Settings.xml`
    (port, name, description, max players, game mode, voice, weather/time sync,
    public master list announce toggle, ...).
  - The game is started with `-nobattleye` (required for ScriptHookV).
- Server browser now reads the live **RageCoop master list**
  (`https://masterserver.ragecoop.com/`) with names, players, game mode, country,
  language, description, P2P/ZeroTier info and direct connect.
- UI reverted to the full GTACoop Remake launcher layout (all tabs: Game, Components,
  Servers, Server Browser, My Server, P2P Share, HUD Designer, Singleplayer, Logs,
  About) with a **black & yellow** theme.
- New **black/gold "RC" logo** (header, About page, app icon).
- Version bumped to 3.0.0.

### Kept (mod support and all launcher features)
- **Addons mod delivery**: `Addons` folder, automatic download to joining players,
  DLC junction packs, OIV packages, scripts/ASI, manifests with SHA-256, session
  cleanup after playing, conflict check, backups and restore.
- **AddonPed+** standalone ped selector mod (script + desktop editor).
- **HUD Designer**, **P2P Share**, **Singleplayer**, **Components** (ScriptHookV,
  SHVDN, OpenIV.asi / RageOpenV), **Server Backup**, **Server Profiles**,
  **moderation dialogs**, **Moderation/live players**, **Logs / Support bundle**.
- Hosting extras: sync server (mods), **Bore relay**, **UPnP**, **short codes**,
  **RC1 join codes**, **Server Mode (VDS)**, firewall rules, port check.
- Turkish / English / Russian UI.

### Notes
- GTA V **Enhanced** is not supported (ScriptHookVDotNet 3 / RageCoop Legacy limit).
- RageCoop client has no auto-connect: the launcher writes the server address,
  username and password into `scripts\RageCoop\Data\RageCoop.Client.Settings.xml`;
  in game press **F9 → Connect**.
- Public RageCoop servers from the server browser start without mod sync (they do
  not run the launcher's SyncServer). Servers hosted by this launcher support both
  mod sync and short codes.

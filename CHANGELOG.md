# Changelog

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

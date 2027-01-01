# RageCoop Remake 3.3.0

Release date: 2027-01-01

This release fixes teleport problems, makes other players' voice chat audible again, adds three new features, and improves stability across the helper script.

---

## Highlights

- **Teleport while in a vehicle now works.** You and your vehicle move together.
- **Other players' voice chat is audible again.** Voice chat settings are now kept in sync with RageCoop.
- **3 new features:** Teleport to Waypoint, Nearest Player, and Push-to-Talk Toggle Mode.
- **Safer teleports.** Landing spots are picked carefully to prevent stuck movement.

---

## Fixed

### Voice chat

- **Cannot hear other players talking.**
  - RageCoop only processes incoming voice packets while its own `Settings.Voice` flag is enabled.
  - The Voice Chat menu now mirrors its switch to that flag every 1.5 seconds.
  - The voice playback thread is restarted automatically if it stops.
- **Voice is on by default.** Old settings files migrate automatically and start with voice chat enabled.

### Teleport

- **Teleport does not work while in a vehicle.**
  - The player is now moved with `SET_PED_COORDS_KEEP_VEHICLE`. The vehicle and its occupants travel together.
  - When you are a passenger in another player's vehicle, the helper leaves the vehicle first, then teleports you on foot.
- **Stuck movement after teleporting to some players.**
  - On-foot targets: you land behind the player instead of on top of them.
  - Vehicle targets: you land beside the vehicle, with clearance based on the vehicle's real size.
  - The ground height is applied when it is close to the target height.
  - Tasks and ragdoll are cleared and velocity is set to zero after the move.
  - Teleporting into a moving vehicle's passenger seat is skipped to prevent soft locks.

---

## Added

1. **Teleport to Waypoint** (F9 → Teleport to Player)
   - Teleports you to the waypoint on your map.
   - Shows the distance to the waypoint.
   - Works on foot and in a vehicle.
2. **Nearest Player** (F9 → Teleport to Player)
   - Teleports you to the closest player with one click.
   - Shows the player name and distance.
3. **Push-to-Talk Toggle Mode** (F9 → Voice Chat)
   - On: press the key once to start talking, press again to stop.
   - Off: hold the key to talk (classic mode).

---

## Stability

- Teleport helpers catch errors instead of breaking the script tick.
- Leaving a vehicle before a teleport is retried until it succeeds.
- RageCoop settings save results are checked and logged.
- Voice settings are synced periodically and the voice playback thread is checked for liveness.
- Each tick section is protected by its own error handler.
- Reflection members are cached, and the HUD reuses a single text object.

---

## Upgrade notes

- Version bumped to **3.3.0** (launcher, launcher WPF, helper script, release tooling).
- Copy `RageCoop.Remake.Client.dll` to `scripts/` in your GTA V folder, or use the launcher.
- `RageCoop.Remake.Client.Settings.json` gets three new fields: `voiceChatEnabled`, `pttToggleMode`, and `settingsVersion`.

---

## Not verified on the build machine

- GTA V was not started on the build machine.
- In-game behavior (teleport, vehicle move, voice playback, menus) was not tested here.
- Please test in game and report any issue with the log at `scripts/RageCoop/Data/RageCoop.Remake.Client.log`.

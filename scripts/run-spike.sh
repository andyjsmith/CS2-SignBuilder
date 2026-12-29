#!/usr/bin/env bash
# Launches Cities: Skylines II through Steam straight into a save, with the SignBuilder spike
# harness armed, and waits for the game to quit on its own.
#
#   scripts/run-spike.sh [mode] [save-guid]
#     mode       "full" (default) runs every spike test; "smoke" only loads, screenshots and quits;
#                "phase1" runs the Phase 1 batch; "e2e" the full end-to-end tests; "led-e2e" LED glow by day and night; "movesave" then "moveload" (with the save's guid) check signs moved the way Move It does survive a fresh-boot load; "despawnsave" then "despawnload" / "despawnload2" (with SignBuilder_Despawn.guid / SignBuilder_Despawn2.guid) check signs on raised roads and removed structures survive a reload; "fade" auto exposure and screen brightness around placement previews; "symbols-e2e" symbol libraries, the symbol picker and symbol signs; "shields-e2e" the US state and Canadian provincial route shields in the designer and on gantries; "theme-e2e" the theme builder: making, saving, using and deleting a theme; "editors-e2e" the designer and the gantry editor, used with the mouse; "place-e2e" signs placed with the mouse, as a player does; "features-e2e" undo and redo, and route markers; "bugs-e2e" editing moved signs, saving twice, failed renders and LED characters ("bugsave-e2e" then "bugsload": scripts/run-bugs.sh); "ui-e2e" only the designer
#                UI tests (a couple of minutes); "debug" bakes one sign and idles with the UI
#                DevTools on localhost:9444 (create spike/done.flag to quit early).
#     save-guid  SaveGameMetadata guid to load (-startGame=...); omit for the ModTest save (or the last save on a
#                first run). Tests only run in the ModTest city.
#
# Needs the Steam launch option `"<game dir>\Cities2.exe" %command%` so the Paradox launcher is
# skipped. runOnce.txt is read once by the game at boot, appended to its command line and deleted.
set -euo pipefail

mode="${1:-full}"
save="${2:-}"
user_dir="$LOCALAPPDATA/../LocalLow/Colossal Order/Cities Skylines II"

if tasklist | grep -qi cities2.exe; then
  echo "Cities2.exe is already running; close it first." >&2
  exit 1
fi

if [[ ! -d "$user_dir/Mods/SignBuilder/Resources/Spike" ]]; then
  echo "The installed Sign Builder is a release build; build it with -p:SignBuilderTests=true first." >&2
  exit 1
fi

mkdir -p "$user_dir/ModsData/SignBuilder"
printf '%s' "$mode" > "$user_dir/ModsData/SignBuilder/spike.flag"
extra=""
# Not for theme-e2e and editors-e2e: developer mode reloads the whole UI when a watched file changes (the Road Builder
# mod's thumbnails, after a city loads), which drops an unsaved theme or design.
[[ "$mode" == "debug" || "$mode" == "uitest" || ( "$mode" == *e2e* && "$mode" != "theme-e2e" && "$mode" != "editors-e2e" && "$mode" != "place-e2e" && "$mode" != "panels-e2e" ) ]] && extra=" -uiDeveloperMode"
# Without a save id, load the test save (its id is recorded by the previous run): "continue" would load whatever
# was played last, and the harness refuses to run in any city but the test one.
guid_file="$user_dir/ModsData/SignBuilder/test-save.guid"
[[ -z "$save" && -f "$guid_file" ]] && save="$(cat "$guid_file")"
if [[ -n "$save" ]]; then
  printf -- '-startGame=%s -noSplash%s' "$save" "$extra" > "$user_dir/runOnce.txt"
else
  printf -- '-continuelastsave -noSplash%s' "$extra" > "$user_dir/runOnce.txt"
fi

# SPIKE_GAME_ARGS: more arguments for the game itself, e.g. --burst-disable-compilation (a crash in one of the game's
# jobs then shows as an exception with a stack trace in Player.log).
if [[ -n "${SPIKE_GAME_ARGS:-}" ]]; then
  "/c/Program Files (x86)/Steam/steam.exe" -applaunch 949230 $SPIKE_GAME_ARGS > /dev/null 2>&1 &
else
  cmd.exe //c start "" "steam://rungameid/949230"
fi
echo "Launched (mode=$mode, save=${save:-last}); waiting for the game to quit..."

# Steam can hold the launch (e.g. a cloud save conflict to confirm): wait up to 5 minutes for the game to start.
started=""
for _ in $(seq 1 60); do
  if tasklist | grep -qi cities2.exe; then started=1; break; fi
  sleep 5
done
if [[ -z "$started" ]]; then
  echo "The game did not start within 5 minutes (is Steam waiting for something?)." >&2
  exit 1
fi

# Hard stop: whatever happens in game, the process is killed after 10 minutes so it is never left running.
for _ in $(seq 1 120); do
  tasklist | grep -qi cities2.exe || break
  sleep 5
done
if tasklist | grep -qi cities2.exe; then
  echo "Still running after 10 minutes: killing Cities2.exe."
  taskkill //IM Cities2.exe //F >/dev/null 2>&1 || true
fi
echo "Game exited. Results: $user_dir/ModsData/SignBuilder/spike"
grep "FAILED" "$user_dir/ModsData/SignBuilder/spike/results.json" || true

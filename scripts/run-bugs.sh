#!/usr/bin/env bash
# What happens to a city's signs when the assembly library is damaged, and when their theme is not installed. Needs a
# test build; each step is a game start of one to two minutes:
#   save       every bug check ("bugs-e2e"), then a city with a sign in a test theme
#   damaged    assemblies.json cut short: every structure must come back from it and its backup
#   elsewhere  as on another PC: no library and no theme. The sign gets the default look, and the player is told
#   with       the theme installed: the sign must get its own look back
#
#   scripts/run-bugs.sh <results-dir> [step...]     (all of them by default, in this order)
#
# It damages and removes ModsData/SignBuilder/assemblies.json on purpose: back that folder up first.
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"
out="$1"
shift
data="$LOCALAPPDATA/../LocalLow/Colossal Order/Cities Skylines II/ModsData/SignBuilder"
theme="sbtest-gone"
mkdir -p "$out"
[[ $# -gt 0 ]] || set -- save damaged elsewhere with

load() {
  bash "$here/run-spike.sh" bugsload "$(cat "$data/SignBuilder_Bugs.guid")"
  for shot in ui sign; do cp "$data/spike/bugsload_$shot.png" "$out/$1_$shot.png" || true; done
}

for step in "$@"; do
  echo "== $step"
  case "$step" in
    save)
      bash "$here/run-spike.sh" bugs-e2e
      rm -rf "${out:?}/$theme"
      mv "$data/Themes/$theme" "$out/$theme"
      ;;
    damaged)
      size="$(stat -c %s "$data/assemblies.json")"
      truncate -s $((size * 6 / 10)) "$data/assemblies.json"
      load damaged
      ;;
    elsewhere)
      rm -rf "$data"/assemblies*.json* "${data:?}/Themes/$theme"
      load elsewhere
      ;;
    with)
      cp -r "$out/$theme" "$data/Themes/$theme"
      load with
      rm -rf "${data:?}/Themes/$theme"
      ;;
    *) echo "Unknown step: $step" >&2; exit 1 ;;
  esac
  cp "$data/spike/results.json" "$out/$step.json"
  cp "$data/../../Logs/SignBuilder.Mod.log" "$out/$step.log"
done

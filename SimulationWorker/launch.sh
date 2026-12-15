#!/usr/bin/env bash
set -euo pipefail
umask 077
: "${FLOTSAM_SLOT:?missing slot}" "${FLOTSAM_WORKER:?missing worker}" "${FLOTSAM_TOKEN:?missing token}" "${FLOTSAM_PIN:?missing pin}"
[[ $FLOTSAM_SLOT =~ ^[1-4]$ ]] || exit 2
root=${FLOTSAM_INSTANCES:-$HOME/flotsam-instances}
slot="$root/$FLOTSAM_SLOT"
export WINEPREFIX="$slot/prefix"
export WINEDLLOVERRIDES="winhttp=n,b${WINEDLLOVERRIDES:+;$WINEDLLOVERRIDES}"
[[ -d $WINEPREFIX && -f $slot/game/Flotsam.exe && -f $slot/game/BepInEx/plugins/SharedSea/FlotsamCoop.dll ]] || { echo "Slot $FLOTSAM_SLOT requires a configured game and Wine prefix" >&2; exit 3; }
cd "$slot/game"
[[ $(sha256sum Flotsam_Data/Managed/Assembly-CSharp.dll | cut -d ' ' -f1) == 24830b47db1bc737c107425d131da4a6f36715bf19416af1e4a1212875e9e698 ]] || { echo 'Wrong game version' >&2; exit 4; }
exec 9>"$slot/worker.lock"
flock -n 9 || { echo "Slot already running" >&2; exit 5; }
# The original player needs a graphics device even in batch mode.
exec xvfb-run -a -s '-screen 0 1024x768x24' wine ./Flotsam.exe -batchmode -screen-width 640 -screen-height 400 -logFile worker.log

#!/usr/bin/env bash
set -euo pipefail
umask 077
kit=$(cd -- "$(dirname -- "$0")/.." && pwd)
root=${FLOTSAM_INSTANCES:-$HOME/flotsam-instances}
[[ ${1:-} =~ ^[1-4]$ ]] || { echo 'Usage: ./prepare.sh SLOT' >&2; exit 2; }
slot="$root/$1"
[[ -d $slot/prefix && -f $slot/game/Flotsam.exe ]] || { echo "Set up a licensed copy and normal sign-in under $slot/{prefix,game} first" >&2; exit 3; }
cd "$slot/game"
[[ $(sha256sum Flotsam_Data/Managed/Assembly-CSharp.dll | cut -d ' ' -f1) == 24830b47db1bc737c107425d131da4a6f36715bf19416af1e4a1212875e9e698 ]] || { echo 'Wrong build' >&2; exit 4; }
for n in winhttp.dll doorstop_config.ini BepInEx/core BepInEx/plugins/SharedSea; do [[ ! -e $n ]] || { echo "Existing loader or plugin $n. Inspect before updating." >&2; exit 5; }; done
mkdir -p BepInEx/plugins
cp -a "$kit/Client/BepInEx/core" BepInEx/
cp -a "$kit/Client/BepInEx/plugins/SharedSea" BepInEx/plugins/
cp "$kit/Client/"{winhttp.dll,doorstop_config.ini,.doorstop_version} .
echo "Slot $1 prepared. The server supplies the launch parameters."

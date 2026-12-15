#!/usr/bin/env bash
set -euo pipefail
umask 077
kit=$(cd -- "$(dirname -- "$0")/.." && pwd)
world=${FLOTSAM_WORLD:-$HOME/.local/share/flotsam-shared-sea/world}
server="$kit/Server-Linux/FlotsamServer"
unit="$HOME/.config/systemd/user/flotsam-shared-sea.service"
case ${1:-run} in
  run) chmod +x "$server" "$kit/SimulationWorker/launch.sh"; exec "$server" --data "$world" ;;
  install)
    [[ $EUID != 0 ]] || { echo 'Run as the user who owns the world.' >&2; exit 2; }
    [[ $kit != *'"'* && $world != *'"'* && $kit != *'%'* && $world != *'%'* ]] || exit 2
    mkdir -p "$(dirname "$unit")" "$world"
    chmod +x "$server" "$kit/SimulationWorker/launch.sh"
    cat >"$unit" <<EOF
[Unit]
Description=Flotsam Shared Sea
After=network.target
[Service]
Type=simple
WorkingDirectory="$kit/Server-Linux"
ExecStart="$server" --data "$world"
Environment="FLOTSAM_INSTANCES=${FLOTSAM_INSTANCES:-$HOME/flotsam-instances}"
UMask=0077
KillMode=mixed
Restart=on-failure
RestartSec=10
TimeoutStopSec=35
[Install]
WantedBy=default.target
EOF
    systemctl --user daemon-reload; systemctl --user enable --now flotsam-shared-sea.service ;;
  status) cat "$world/status.json"; printf '\n' ;;
  stop) printf stop >"$world/stop.request" ;;
  backup)
    dest=${2:-"$(dirname "$world")/backup-$(date +%Y%m%d-%H%M%S)"}
    [[ -f $world/ocean.db ]] || exit 3
    mkdir "$dest"; "$server" --data "$world" --backup "$dest/ocean.db"
    for file in server.pfx room.key server.json admin.hash capacity.json; do if [[ -f $world/$file ]]; then cp -p "$world/$file" "$dest/"; fi; done
    echo "Backup saved to $dest" ;;
  restore)
    [[ ! -e $world && -f ${2:?backup folder required}/ocean.db && -f $2/server.pfx && -f $2/server.json ]] || { echo 'Stop server and rename the old world folder first' >&2; exit 3; }
    mkdir -p "$world"; for file in server.pfx room.key server.json admin.hash capacity.json ocean.db; do if [[ -f $2/$file ]]; then cp -p "$2/$file" "$world/"; fi; done ;;
  *) echo 'Usage: bash Tools/linux.sh run|install|status|stop|backup|restore' >&2; exit 2 ;;
esac

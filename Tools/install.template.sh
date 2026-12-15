#!/usr/bin/env bash
set -Eeuo pipefail
umask 077
export LC_ALL=C.UTF-8
lang=${SEA_LANG:-zh}
if [[ ${1:-} == --en || ${1:-} == --zh ]]; then lang=${1#--}; shift
elif [[ -t 0 && -z ${SEA_LANG:-} && ${1:-} != --check ]]; then
 read -r -p '语言 / Language  [1 中文, 2 English]  ' choice || choice=1
 if [[ $choice == 2 || $choice == en ]]; then lang=en; fi
fi
msg(){ if [[ $lang == en ]]; then printf '%s' "$2"; else printf '%s' "$1"; fi; }
fail(){ printf '%s\n' "$*" >&2; exit 1; }
[[ $(uname -s) == Linux && $(uname -m) == x86_64 ]] || fail "$(msg '需要 Linux x86_64' 'Linux x86_64 required') "
[[ ${EUID} == 0 ]] || fail "$(msg '请用 sudo bash install.sh 运行' 'Run with sudo') "
for tool in systemctl getent getconf sha256sum gzip base64 tail awk install id mktemp ss useradd runuser curl flock; do command -v "$tool" >/dev/null || fail "$(msg 缺少依赖 'Missing dependency') $tool"; done
getconf GNU_LIBC_VERSION >/dev/null || fail "$(msg '需要 glibc' 'glibc required') "
[[ -d /run/systemd/system ]] || fail "$(msg '需要 systemd' 'systemd is required') "
[[ $(df -Pk /opt | awk 'END{print $4}') -gt 320000 ]] || fail "$(msg '可用磁盘空间不足' 'Insufficient disk space') "
mode=${1:-auto}
[[ $mode == auto || $mode == install || $mode == --check || $mode == --upgrade ]] || fail 'Usage: sudo bash install.sh [--zh|--en] [--check|--upgrade]'
base=/opt/flotsam
dir=/var/lib/flotsam/sea
unit=flotsam@sea.service
stage=$(mktemp -d /opt/shared-sea-check.XXXXXXXX)
cleanup(){ [[ "$stage" =~ ^/opt/shared-sea-check\.[a-zA-Z0-9]+$ ]] && rm -rf -- "$stage"; }
trap cleanup EXIT
line=$(awk '/^__SEA_PAYLOAD__$/{print NR+1;exit}' "$0")
[[ $line =~ ^[0-9]+$ ]] || fail "$(msg '安装文件已损坏' 'Missing payload') "
tail -n +"$line" "$0" | base64 -d | gzip -dc >"$stage/FlotsamServer"
printf '%s  %s\n' '@SHA@' "$stage/FlotsamServer" | sha256sum --check --status || fail "$(msg '完整性校验失败' 'Checksum mismatch') "
chmod 755 "$stage/FlotsamServer"
export DOTNET_BUNDLE_EXTRACT_BASE_DIR="$stage/bundle"
"$stage/FlotsamServer" --data "$stage/check" --self-test || fail "$(msg '启动检查失败，请检查 OpenSSL 与 glibc' 'Runtime check failed') "
if [[ $mode == --check ]];then echo "$(msg '环境检查通过' 'Environment ready')";exit 0;fi
exec 9>/run/lock/shared-sea-upgrade.lock
flock -n 9 || fail "$(msg '已有更新正在运行' 'Another update is running')"
if [[ -f "$base/FlotsamServer" && ! -e "$dir/ocean.db" ]];then fail "$(msg '已有其他实例，请先核实' 'Existing installation found') ";fi
idle_check(){
 if systemctl is-active --quiet "$unit";then
  active_port=$(awk -F'"port"[[:space:]]*:[[:space:]]*' 'NF>1 {split($2,p,/[^0-9]/); print p[1];exit}' "$dir/status.json")
  [[ $active_port =~ ^[0-9]{1,5}$ ]] || fail "$(msg '无法确认当前端口' 'Cannot read active port') "
  # Web and game traffic share a listener. Check actual player/worker state twice.
  local sample now pid
  pid=$(systemctl show "$unit" -p MainPID --value)
  local last=-1 stamp
  for sample in 1 2; do
   now=$(date +%s)
   stamp=$(awk -v now="$now" -v last="$last" -v pid="$pid" '
    function number(key, x){x=$0;if(!sub("^.*\""key"\"[ ]*:[ ]*", "", x))return -1; if(x!~/^[0-9]+[,}]/)return -1;return x+0}
    {age=now-number("time"); if(pid+0>0 && number("pid")==pid+0 && number("time")>last && age>=0 && age<6 && number("online")==0 && number("workers")==0) ok=1}
    END{if(ok)print number("time");exit !ok}' "$dir/status.json") || fail "$(msg '仍有玩家或无法确认状态，请在空服时更新' 'Players online or stale status. Upgrade while idle.')"
   last=$stamp
   if [[ $sample == 1 ]];then sleep 2;fi
  done
 fi
}
if [[ -e "$dir/ocean.db" || -e "$dir/admin.hash" || -e "$dir/room.key" || -f "$base/FlotsamServer" ]];then
 mode=--upgrade
 echo "$(msg '检测到已有服务器，将备份并保留所有配置与存档。' 'Existing server found. Backing up and preserving settings and saves.')"
fi
active_port=''
idle_check
if [[ $mode == --upgrade ]];then
 if [[ -z $active_port && -r /etc/systemd/system/flotsam@sea.service ]];then
  active_port=$(awk '/^ExecStart=/ {for(i=1;i<NF;i++) if($i=="--port"){print $(i+1);exit}}' /etc/systemd/system/flotsam@sea.service)
 fi
 [[ -n $active_port && -s $dir/room.key && -s $dir/admin.hash && -s $dir/server.pfx && -s $dir/ocean.db ]] || fail "$(msg '未找到完整的服务器数据，已取消升级' 'Incomplete server data. Upgrade cancelled') "
 port=$active_port
else
 read -r -p "$(msg '本机监听端口 [8080]' 'Local TCP port [8080]  ') " port;port=${port:-8080}
fi
[[ $port =~ ^[0-9]{1,5}$ ]] && ((10#$port>=1 && 10#$port<=65535)) || fail "$(msg '端口无效' 'Invalid port') "
port=$((10#$port))
if [[ -n $(ss -Hlt "sport = :$port") ]];then
 systemctl is-active --quiet "$unit" && [[ -s $dir/status.json ]] && grep -Eq '"port"[ ]*:[ ]*'"$port"'[,}]' "$dir/status.json" || fail "$(msg '端口正在使用' 'Port already in use') "
fi
if [[ $mode != --upgrade ]];then
IFS= read -r -s -p "$(msg '房间口令 (8–80)' 'Room code (8–80)  ') " room;printf '\n'
IFS= read -r -s -p "$(msg '独立管理密码 (12–128)' 'Admin password (12–128)  ') " admin;printf '\n'
IFS= read -r -s -p "$(msg '确认管理密码' 'Repeat admin password  ') " again;printf '\n'
[[ ${#room} -ge 8 && ${#room} -le 80 && $room != ' '* && $room != *' ' && ! $room =~ [[:cntrl:]] ]] || fail "$(msg '房间口令无效' 'Invalid room code') "
[[ $admin == "$again" && $admin != "$room" && ${#admin} -ge 12 && ${#admin} -le 128 ]] || fail "$(msg '管理密码不一致、太短或与房间口令相同' 'Check admin password') "
printf '%s' "$room" > "$stage/check/room.key"
printf '%s\n' "$admin" | "$stage/FlotsamServer" --data "$stage/check" --set-admin
unset room admin again
fi
getent passwd flotsam >/dev/null || useradd --system --user-group --home-dir /var/lib/flotsam --shell /usr/sbin/nologin flotsam
[[ $(id -u flotsam) != 0 ]] || fail "$(msg '无效服务账户' 'Unsafe service user') "
install -d -m 755 -o root -g root "$base"
install -d -m 700 -o flotsam -g flotsam /var/lib/flotsam "$dir" /var/lib/flotsam/bundle
service=/etc/systemd/system/flotsam@sea.service
cat >"$stage/unit" <<UNIT
[Unit]
Description=Shared Sea multiplayer and HTTPS admin
After=network.target
[Service]
Type=simple
User=flotsam
Group=flotsam
WorkingDirectory=/opt/flotsam
ExecStart=/opt/flotsam/FlotsamServer --data /var/lib/flotsam/sea --listen 0.0.0.0 --port $port
Environment=DOTNET_BUNDLE_EXTRACT_BASE_DIR=/var/lib/flotsam/bundle
UMask=0077
Restart=on-failure
RestartSec=5
TimeoutStopSec=35
NoNewPrivileges=yes
AmbientCapabilities=CAP_NET_BIND_SERVICE
CapabilityBoundingSet=CAP_NET_BIND_SERVICE
PrivateTmp=yes
ProtectSystem=strict
ProtectHome=yes
ReadWritePaths=/var/lib/flotsam
[Install]
WantedBy=multi-user.target
UNIT
was=0; if systemctl is-active --quiet "$unit";then was=1;fi
backup=$(mktemp -d /var/backups/shared-sea-XXXXXXXX)
if [[ -e "$base/FlotsamServer" ]];then cp -p "$base/FlotsamServer" "$backup/FlotsamServer";fi
if [[ -e $service ]];then cp -p "$service" "$backup/old.service";fi
idle_check
if [[ $was == 1 ]];then systemctl stop "$unit";fi
if ! cp -a "$dir" "$backup/sea";then if [[ $was == 1 ]];then systemctl start "$unit";fi;fail "$(msg '备份失败' 'Backup failed') ";fi
rollback(){
 trap - ERR
 systemctl stop "$unit" || true
 if [[ -e "$backup/FlotsamServer" ]];then install -m 755 "$backup/FlotsamServer" "$base/FlotsamServer";else rm -f -- "$base/FlotsamServer";fi
 if [[ -f "$backup/old.service" ]];then install -m 644 "$backup/old.service" "$service";else systemctl disable "$unit" || true;rm -f -- "$service";fi
 mv -- "$dir" "$backup/failed-sea";cp -a "$backup/sea" "$dir"
 systemctl daemon-reload
 if [[ $was == 1 ]];then systemctl enable --now "$unit";fi
 fail "$(msg '更新失败，已尝试回滚' 'Upgrade failed, rollback attempted') $backup"
}
trap rollback ERR
install -m 755 -o root -g root "$stage/FlotsamServer" "$base/FlotsamServer.new"
mv -f -- "$base/FlotsamServer.new" "$base/FlotsamServer"
if [[ $mode != --upgrade ]];then
install -m 600 -o flotsam -g flotsam "$stage/check/room.key" "$dir/room.key"
install -m 600 -o flotsam -g flotsam "$stage/check/admin.hash" "$dir/admin.hash"
fi
# Preserve an existing operator-managed unit and any custom arguments when updating.
if [[ $mode != --upgrade || ! -f $service ]];then install -m 644 -o root -g root "$stage/unit" "$service";fi
systemctl daemon-reload
systemctl enable --now "$unit"
ready=0
for i in {1..45};do
 if [[ -s "$dir/status.json" ]] && grep -Fq '"version":"0.4.4"' "$dir/status.json" &&
    grep -Fq "\"pid\":$(systemctl show "$unit" -p MainPID --value)," "$dir/status.json" &&
    curl -ksSf --noproxy '*' --max-time 2 "https://127.0.0.1:$port/" -o "$stage/page" 2>/dev/null && grep -q 'Shared Sea\|SHARED SEA' "$stage/page";then ready=1;break;fi
 sleep 1
done
[[ $ready == 1 ]]
trap - ERR
if [[ $lang == en ]]; then
 printf 'Ready. Game IP:%s   Web https://IP:%s/\nService %s\nBackup %s\nUse the mapped external port when applicable.\n' "$port" "$port" "$unit" "$backup"
else
 printf '安装或升级完成。游戏 IP:%s   管理端 https://IP:%s/\n服务 %s\n备份 %s\n如有端口映射请使用外部端口。\n' "$port" "$port" "$unit" "$backup"
fi
exit 0
__SEA_PAYLOAD__

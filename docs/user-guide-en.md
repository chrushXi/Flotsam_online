# Shared Sea · Flotsam Multiplayer 0.4.3

[中文说明](user-guide-zh.md)　·　[Gift and trade screens](images/gift-trade-flow.jpg)　·　[Web console](images/web-console.png)

## Join a game

1. Close Flotsam and the local server. Open `Flotsam-SharedSea-Setup.exe`. Select the directory containing `Flotsam.exe`. Choose **Install** for a new copy, **Upgrade** for an older release or **Repair** for damaged files. Wait for **已安装 · 文件完整**.
2. If the Epic release resets your language at startup, **修复中文重启失效** applies Simplified Chinese when the game loads. Click the same button again to disable it before choosing another language. Installing and uninstalling leave `PlayerSettings.json` untouched.
3. Launch the game through Epic and wait for your profile to load. Click **多人游戏 / F8** at the top right of the main menu. Select **加入服务器** (Join), enter the server address, captain name and room code, then click **连接并加入**.
4. The first player follows the in-game prompts to create a town. Other players can join after the first save. In standard mode the administrator can limit concurrent players. Offline towns do not take up online slots. Set the limit to 0 for no cap.

| Address in the game | Connection |
|---|---|
| `127.0.0.1` | This computer, TCP port 80 |
| `127.0.0.1:8080` | This computer, TCP port 8080 |
| `192.168.1.20` | Example LAN computer, default port 80 |
| `192.168.1.20:8080` | Example LAN computer, explicit port 8080 |

The client ships with an empty server list. For a remote game, enter the host’s IP without a scheme or path. If the host uses port forwarding, enter the **external port**. Ports range from 1 to 65535. Use `[address]:port` for IPv6 with a port. Pick a unique name of up to 24 characters. Room codes must contain 8–80 characters with no leading or trailing spaces.

## Reconnect and keep your town

After a successful connection, **加入服务器** shows saved servers. Opening the list checks availability, latency and online players. Checks repeat about every 15 seconds. A transient network failure triggers one automatic retry. Click an available row or **加入** to join. A checking or unreachable server cannot be joined. You can still refresh, edit or remove it. Use **添加** to add another server. Confirming removal deletes that bookmark and its saved connection trust on this computer. Your server-side town stays in place.

- Each bookmark has its own address, name and room code. Windows protects the saved code for the current account. You may need to type it again under a different account. Some older releases only saved the name, so you may need to enter the address and code once after an upgrade.
- Back up `BepInEx\config\SharedSea` privately before changing computers. Preserve the `.key` files to reconnect to your town. Knowing the name alone will not recover a town. Keep these files, world folders and administrator credentials private.
- The client handles encrypted connections and server identity automatically. No manual fingerprint is required. Check an unexpected server identity change with the host. Keep `server.pfx` when moving the server. The installer does not enforce a specific game build hash. Multiplayer still checks protocol, save and map compatibility.

## At sea

| Action | Controls |
|---|---|
| Captain’s cabin | Press **F8** or click the fleet card at the top right. Toggle nameplates, distance, the mini-map, roster and map markers on the fleet tab. |
| Show or hide the HUD | Press **F9**. Gift, trade and chat alerts remain available. |
| Save and leave | Your town normally syncs every 15 seconds. Choose **F8 → Fleet → Go offline** and wait for the handoff. Leaving as the LAN host closes the room. A forced exit may lose unconfirmed changes. |
| Window layout | Drag the fleet title or the mini-map top bar to move each window. Drag its edges to resize proportionally, usually from 60% to 200% depending on the screen. The client saves the layout locally. Use **F8 → Fleet → Reset layout** to restore it. |
| Mini-map | Scroll to zoom, drag inside the chart to pan and right-click to add or remove up to five waypoints. Empty resource sites disappear from the mini-map. The world map keeps the original markers. |
| World time | The administrator can freeze or resume the world and select 1×–3× speed. An unfrozen world advances while the server runs, even when empty. |
| Public and private messages | Open **F8 → 聊天**. Select **公频** for everyone or **私聊** and a captain for a private conversation. Only the two participants receive a private message. Messages stay in this play session. The admin log does not store chat text. |

**Offline orders.** Place a salvage marker in the game, enable the desired items, leave available workers and suitable storage, then sign out normally. Waypoints only mark locations. The server can process eligible floating items and supported production queues. Reserved items, special missions and full crew simulation are outside this feature. Freezing the world or shutting down the host pauses work. After upgrading, join and save once with the new client to send orders.

**Network and delays.** With 0.4.3 on both ends, the game uses encrypted TCP push for chat, inventory and trades. Clients upload routine state roughly once per second. A separate movement channel targets 60 Hz. Older compatible connections retain polling. Checkpoints and trades still need confirmation. If the game is waiting, check the runtime log for queue, validation, lock and processing times as well as network delay.

### Gifts and trades

Both captains must be online, fully loaded and within **40 m**. Open **F8 → 赠与和交易** and pick a captain. Select one type of available warehouse item and a quantity from 1 to 99, up to the available stock. Reserved, special and quest items are excluded.

- **Gifts** — Choose **赠与**, select an item and send it. The recipient clicks the gift box on the right or unwraps it under **F8 → 礼物**. Check the item card, then choose **领取** (Claim) or **婉拒** (Decline). The sender can withdraw the gift before it is claimed.
- **Trades** — Choose **发起交易** and send an offer. The recipient opens **查看报价 → 选择我的物品**, picks a different item and sends a counteroffer. Both sides may revise the offer or ask for more, less or a different item. Review the latest card and choose **同意交易** to accept. Wait for confirmation from both inventories.
- The picker, cards and notifications use the game’s inventory icons. The final **已领取礼物** or **交易完成** message confirms delivery. Offers last about three minutes. Keep enough storage space, let pending salvage finish and remain online while the trade settles.

[Gift notification](images/gift.png)　·　[Trade card](images/trade.png)　·　[Private chat](images/chat.png)

## Host a LAN room

Open **F8 → 局域网联机**. Set a listening port, captain name and room code. You can generate and copy a random code. Choose **创建局域网房间**. Give friends on your network your LAN IP and room code. Include the port if it differs from 80. If another application uses the port, choose a free one and allow inbound TCP for it on your private network as needed.

While the room is running, open `https://127.0.0.1:PORT/` on the host computer. On first use set a separate admin password locally. Verify the self-signed certificate before signing in. Multiple players can share one IP, so check the address before kicking or banning.

Close the room before backing up the entire `FlotsamMultiplayer\Server-Windows\world` directory. Offline orders pause while the host is closed.

## Install or update a public server

Use Linux x86_64 with glibc and systemd. The archive includes the runtime. The installer checks system utilities, disk space, SQLite and TLS. Extract `SharedSea-Linux-x64.zip`. It contains just `install.sh`. Run these commands in the extracted directory.

```bash
sudo bash install.sh --check
sudo bash install.sh
```

Enter the **local TCP listening port** (default `8080`), the room code and a separate administrator password. Use 12–128 characters for the administrator password. The installer hides password input. The systemd service continues running after you close the terminal and starts at boot. Allow or forward the selected TCP port as required by your network.

- Players enter `PUBLIC_IP:EXTERNAL_PORT` in the game. Administrators open `https://PUBLIC_IP:EXTERNAL_PORT/` in a browser. The HTTP landing page directs browsers to HTTPS. The built-in certificate is self-signed, so browsers may warn you. Verify the certificate through a trusted channel before entering the admin password. The game and console use the same external port.
- To upgrade, wait for all players and simulation workers to disconnect, then run `sudo bash install.sh --en --upgrade` from the new package. The script checks the idle state and backs up the server. It keeps the port, passwords, certificate and world. If data is incomplete, verify the previous installation and backups first. Reload the console after the upgrade.
- The service is `flotsam@sea.service`. The executable is `/opt/flotsam/FlotsamServer`. Data lives in `/var/lib/flotsam/sea`. Upgrade backups are under `/var/backups/shared-sea-*`. For a separate full backup, wait for players to leave, stop the service, copy the entire data directory and restart the service. Protect the backup because it contains private keys.

```bash
sudo systemctl status flotsam@sea.service --no-pager
sudo journalctl -u flotsam@sea.service -n 100 --no-pager
```

## Web administration

Sign in with the admin password. Change the language at the top right. The console uses secure WebSocket (WSS) on the same port for the active page, usually once a second. Stock changes, world saves, freezes and rule changes receive individual receipts. Login, credential operations and exports use HTTPS. The console reconnects automatically. If the outcome is unknown, check stock history, saves or audit entries before submitting again.

| Page | Operations |
|---|---|
| Overview | Follow online players, system load and world time. Offline earnings combines each player’s most recent absence. World resources sums available stock across towns and excludes uncollected sea resources. Both charts show the top six items. |
| Players | Search by name, IP, item or status. Inspect or adjust stock, kick or ban. Offline towns can be renamed or deleted. |
| Inventory | Open a town and search by Chinese name, English name or item ID. Add or subtract 1–99 units. A negative number subtracts. Offline requests wait for the next login. A saved status confirms the change. Removing a record does not reverse it. |
| Offline earnings | Select a town to inspect the last 20 absences, including deposited salvage, production, costs and worker net changes. Unclaimed bonus items are excluded. See the [sample report](images/web-income.png). |
| World saves | A manual save waits for online towns to sync. Loading disconnects everyone and restores towns, stock, waypoints, offline reports and world progress. The last three pre-restore snapshots are kept. |
| World settings | Adjust capacity, speed, resource multipliers and world autosaves. Town sync and manual saves continue when autosave is off. |
| Audits and runtime logs | Filter or export security and game events. Pause scrolling or download the current log. Manage IP bans and notes on the ban page. |
| Server settings | View or replace the room code. Changing the administrator password signs you out. Update local bookmarks after a room code change. |

**Reset is irreversible.** Typing `RESET` and confirming disconnects players and clears towns, stock, map progress, trades, resource tasks, bans, charts and application history. The port, certificate, login settings and separate backups remain. The next player creates a new sea.

## Troubleshooting

- **Unable to join** — Check the external port, room code and profile loading status. Check the current number of players and the online limit. When a sea is first created, let the first player finish loading before joining.
- **Name already taken** — Returning players should restore their own `.key` files. New players need a unique name. Use one device per identity at a time.
- **Missing F8 button or errors after a game update** — Close the game and choose **一键修复**. Check `BepInEx\LogOutput.log` if the issue persists. Redact personal information before sharing logs. Future game changes may affect compatibility.
- **Uninstall** — Close the game and local server, then select **卸载** in the installer. Identities, bookmarks, HUD preferences, local worlds and single-player saves remain in place.

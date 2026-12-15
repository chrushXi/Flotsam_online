param([ValidateSet('Install','Uninstall','Start','Stop','Backup','Status','Restore')][string]$Action='Install',
      [string]$GameDir='', [string]$BackupDir='')
$ErrorActionPreference='Stop'
$kit=Split-Path -Parent $PSScriptRoot
if(!$GameDir){$GameDir=Split-Path -Parent $kit}
$game=(Resolve-Path -LiteralPath $GameDir).Path
$server=Join-Path $kit 'Server-Windows\FlotsamServer.exe'
$world=Join-Path $kit 'Server-Windows\world'
function Test-WorldRunning {
    if(!(Test-Path -LiteralPath "$world\ocean.lock")){return $false}
    try{$h=[IO.File]::Open("$world\ocean.lock",'Open','ReadWrite','None');$h.Dispose();return $false}catch{return $true}
}
function Save-WorldBackup {
    if(!(Test-Path -LiteralPath "$world\ocean.db")){throw '此目录尚无联机世界'}
    $dest=Join-Path $kit ('Backups\world-'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
    New-Item -ItemType Directory -Path $dest | Out-Null
    & $server --data $world --backup "$dest\ocean.db"
    if($LASTEXITCODE -ne 0){throw '世界备份未完成'}
    foreach($name in 'server.json','server.pfx','room.key','admin.hash','capacity.json'){
        if(Test-Path -LiteralPath "$world\$name"){Copy-Item -LiteralPath "$world\$name" -Destination $dest}
    }
    Write-Host "已备份至 $dest，请妥善保管，不要发给好友。"
}
if($Action -eq 'Backup'){Save-WorldBackup;return}
if($Action -eq 'Start'){& $server --data $world; if($LASTEXITCODE){throw '服务器未正常结束，请检查上方错误'};return}
if($Action -eq 'Stop'){if(Test-WorldRunning){Set-Content -LiteralPath "$world\stop.request" -Value stop;Write-Host '已请求保存并停服。'}else{Write-Host '服务器已停止。'};return}
if($Action -eq 'Status'){if((Test-WorldRunning) -and (Test-Path -LiteralPath "$world\status.json")){Get-Content -LiteralPath "$world\status.json" -Raw|ConvertFrom-Json|Format-List}else{Write-Host '服务器已停止。'};return}
if($Action -eq 'Restore'){
    if(!$BackupDir){throw '请传入 -BackupDir 备份目录'}
    $from=(Resolve-Path -LiteralPath $BackupDir).Path
    if(Test-WorldRunning){throw '请先停服'}
    foreach($name in 'ocean.db','server.pfx','server.json'){if(!(Test-Path -LiteralPath "$from\$name" -PathType Leaf)){throw "备份缺少 $name"}}
    if(Test-Path -LiteralPath $world){throw '请先将原 world 文件夹改名留存，再执行恢复。'}
    New-Item -ItemType Directory -Path $world | Out-Null
    foreach($name in 'ocean.db','server.pfx','server.json','room.key','admin.hash','capacity.json'){
        if(Test-Path -LiteralPath "$from\$name"){Copy-Item -LiteralPath "$from\$name" -Destination $world}
    }
    Write-Host '已恢复备份，启动前请检查 server.json。';return
}
# The legacy .cmd entry points use the same ownership checks and manifest as the installer.
$setup=Join-Path $kit 'Release\Flotsam-SharedSea-Setup.exe'
if(!(Test-Path -LiteralPath $setup -PathType Leaf)){throw '请先构建或下载联机安装器。'}
$command=if($Action -eq 'Uninstall'){'--uninstall'}else{'--install'}
$process=Start-Process -FilePath $setup -ArgumentList @($command,('"'+$game+'"')) -WindowStyle Hidden -PassThru -Wait
if($process.ExitCode){throw '未完成操作。请关闭游戏，打开联机安装器查看具体原因。'}
if($Action -eq 'Uninstall'){Write-Host '已卸载联机插件，保留身份、设置和存档。'}
else{Write-Host '安装完成。进入主菜单后，点击右上角多人游戏或按 F8。'}

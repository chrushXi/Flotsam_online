$ErrorActionPreference='Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)
$setup=(Resolve-Path Release/Flotsam-SharedSea-Setup.exe).Path
$test=Join-Path $PWD ('.build\setup-check-'+[guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path "$test\Flotsam_Data\Managed" -Force | Out-Null
Copy-Item -LiteralPath ..\Flotsam.exe -Destination $test
Copy-Item -LiteralPath ..\Flotsam_Data\Managed\Assembly-CSharp.dll -Destination "$test\Flotsam_Data\Managed"
function Invoke-SetupCheck([string]$verb,[int]$expected,[string]$folder=$test){$p=Start-Process -FilePath $setup -ArgumentList @("--$verb",('"'+$folder+'"')) -WindowStyle Hidden -Wait -PassThru; if($p.ExitCode -ne $expected){throw "$verb expected $expected got $($p.ExitCode)"};"PASS $verb $expected"}
Invoke-SetupCheck detect 0 (Resolve-Path ..).Path
Invoke-SetupCheck preview 0 (Join-Path $PWD '.build/setup-look.png')
Invoke-SetupCheck status 12
$settings=Join-Path $test 'PlayerSettings.json'
Set-Content -LiteralPath $settings -Value 'existing preferences'
$before=(Get-FileHash -LiteralPath $settings).Hash
Set-Content -LiteralPath "$test\Flotsam_Data\Managed\Assembly-CSharp.dll" -Value 'a different game build'
Invoke-SetupCheck install 0
Invoke-SetupCheck chinese-on 0
if(!(Test-Path -LiteralPath "$test\BepInEx\config\SharedSea\chinese.enabled")){throw 'missing Chinese marker'}
Invoke-SetupCheck chinese-off 0
Invoke-SetupCheck status 13
$files=Get-Content -LiteralPath "$test\BepInEx\config\SharedSea\install.json" -Raw -Encoding UTF8 | ConvertFrom-Json
if($files.Count -ne 23){throw 'Unexpected install manifest'}
foreach($file in $files){
    if((Get-FileHash -LiteralPath (Join-Path $test $file.path)).Hash -ne $file.sha){throw "Installed hash mismatch: $($file.path)"}
}
if((Get-FileHash -LiteralPath "$test\FlotsamMultiplayer\Server-Windows\FlotsamServer.exe").Hash -ne (Get-FileHash -LiteralPath .build/installer/windows/FlotsamServer.exe).Hash){throw 'Host mismatch'}
"PASS all 23 installed payload hashes"
$plugin="$test\BepInEx\plugins\SharedSea\FlotsamCoop.dll"
$identity="$test\BepInEx\config\SharedSea\identity.test"
Set-Content -LiteralPath $identity -Value 'keep'
Set-Content -LiteralPath $plugin -Value 'changed'
Remove-Item -LiteralPath "$test\BepInEx\core\BepInEx.dll"
Invoke-SetupCheck status 14
Invoke-SetupCheck repair 0
Invoke-SetupCheck status 13
if((Get-FileHash -LiteralPath $plugin).Hash -ne (Get-FileHash -LiteralPath Client/BepInEx/plugins/SharedSea/FlotsamCoop.dll).Hash){throw 'Plugin mismatch'}
if(!(Get-ChildItem -LiteralPath "$test\FlotsamMultiplayer\Backups" -Recurse -File | Where-Object Name -eq FlotsamCoop.dll)){throw 'no backup'}
Invoke-SetupCheck uninstall 0
Invoke-SetupCheck status 12
if((Test-Path -LiteralPath $plugin) -or (Test-Path -LiteralPath "$test\winhttp.dll") -or !(Test-Path -LiteralPath $identity)){throw 'uninstall failed'}
Set-Content -LiteralPath "$test\winhttp.dll" -Value 'thirdparty'
Invoke-SetupCheck status 15
Invoke-SetupCheck install 1
if((Get-Content -LiteralPath "$test\winhttp.dll") -ne 'thirdparty'){throw 'conflict protection failed'}
if((Get-FileHash -LiteralPath $settings).Hash -ne $before){throw 'preferences changed'}
"PASS retained identity + protected other loader + untouched game settings"

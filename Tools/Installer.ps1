$ErrorActionPreference='Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)
$dotnet=if(Test-Path .build/sdk/dotnet.exe){(Resolve-Path .build/sdk/dotnet.exe).Path}else{(Get-Command dotnet).Source}
$dir=Join-Path $PWD '.build/installer';[IO.Directory]::CreateDirectory($dir)|Out-Null
[IO.Directory]::CreateDirectory((Join-Path $PWD 'Release'))|Out-Null
# Never package a stale staged DLL left by a test run or an interrupted build.
$clientArgs=@('build','Source/Client/Client.csproj','-c','Release','-p:SeaTest=false')
if(Test-Path -LiteralPath 'Source/Client/obj/project.assets.json'){$clientArgs+='--no-restore'}
& $dotnet @clientArgs
if($LASTEXITCODE){throw 'Release client build failed'}
$plugin='Source/Client/bin/Release/netstandard2.1/FlotsamCoop.dll'
$pluginText=[Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $plugin).Path))
if($pluginText -match 'ProbeAction|CaptureHud|TestTick|UsePublic|DefaultRoom' -or $pluginText -notmatch 'ServerAddress'){throw 'Unexpected client build'}
Copy-Item -LiteralPath $plugin -Destination 'Client/BepInEx/plugins/SharedSea/' -Force
$base=(Resolve-Path Client).Path
$serverDir=Join-Path $dir 'windows'
& $dotnet publish Source/Server/Server.csproj -c Release -r win-x64 --self-contained true --no-restore '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' '-p:DebugType=None' -o $serverDir
if($LASTEXITCODE){throw 'Windows server build failed'}
$files=@(Get-ChildItem -LiteralPath $base -File -Force -Recurse|Where-Object { $_.FullName -match '\\BepInEx\\core\\[^\\]+\.(xml|dll)$|\\BepInEx\\plugins\\SharedSea\\FlotsamCoop\.dll$|\\(winhttp\.dll|doorstop_config\.ini|\.doorstop_version)$' })+@(Get-Item (Join-Path $serverDir 'FlotsamServer.exe'))
if($files.Count -ne 23){throw "Unexpected payload count $($files.Count)"}
$manifest=@();$dest=Join-Path $dir 'payload.zip';if(Test-Path $dest){Remove-Item -LiteralPath $dest}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip=[IO.Compression.ZipFile]::Open($dest,[IO.Compression.ZipArchiveMode]::Create)
try{foreach($file in $files){$relative=if($file.Name -eq 'FlotsamServer.exe'){'FlotsamMultiplayer\Server-Windows\FlotsamServer.exe'}else{$file.FullName.Substring($base.Length+1)}
$manifest+=@{path=$relative;sha=(Get-FileHash -LiteralPath $file.FullName).Hash};[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file.FullName,$relative.Replace('\','/'),[IO.Compression.CompressionLevel]::Fastest)|Out-Null}}finally{$zip.Dispose()}
[IO.File]::WriteAllText("$dir/manifest.json",(ConvertTo-Json -InputObject $manifest -Compress))
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$compiler=Get-ChildItem (Join-Path (Split-Path -Parent $dotnet) 'sdk\*\Roslyn\bincore\csc.dll')|Sort-Object FullName -Descending|Select-Object -First 1
$refs=@('mscorlib','System','System.Core','System.Windows.Forms','System.Drawing','System.Web.Extensions','System.IO.Compression','System.IO.Compression.FileSystem')|ForEach-Object {"/reference:$fx\$_.dll"}
& $dotnet $compiler.FullName /nologo /nostdlib+ /target:winexe /win32icon:Source/Installer/Sea.ico /resource:Source/Installer/Sea.png,sea.logo /langversion:latest /optimize+ /platform:x64 @refs "/resource:$dir\manifest.json,sea.manifest" "/resource:$dest,sea.payload" /out:Release/Flotsam-SharedSea-Setup.exe Source/Installer/Package.cs Source/Installer/Window.cs
if($LASTEXITCODE){throw 'Setup build failed'}
Get-Item -LiteralPath Release/Flotsam-SharedSea-Setup.exe|Select-Object Name,Length

param([switch]$SkipTests)
$ErrorActionPreference='Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)
$dotnet=if(Test-Path -LiteralPath '.build\sdk\dotnet.exe'){(Resolve-Path '.build\sdk\dotnet.exe').Path}else{(Get-Command dotnet).Source}
function Invoke-BuildCommand { & $dotnet @args; if($LASTEXITCODE){throw "dotnet failed: $args"} }
# Keep the installed Windows server under installer control, including during development.
& (Join-Path $PSScriptRoot 'Installer.ps1')
if(!$?){throw 'Windows package build failed'}
if(!$SkipTests){
    Invoke-BuildCommand run --project Tests/Tests.csproj -c Release
    & (Join-Path $PSScriptRoot 'TestInstaller.ps1')
    if(!$?){throw 'Windows installer tests failed'}
}
Invoke-BuildCommand publish Source/Server/Server.csproj -c Release -r linux-x64 --self-contained true '-p:PublishSingleFile=true' '-p:EnableCompressionInSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' '-p:DebugType=None' -o Server-Linux
& python (Join-Path $PSScriptRoot 'PackLinux.py')
if($LASTEXITCODE){throw 'Linux package build failed'}

<#
  Builds a self-contained copy of the app (no .NET needed on the target PC).

    .\build.ps1                 # -> .\publish\Island.exe
    .\build.ps1 -Zip            # also makes .\IslandDock-win-x64.zip
    .\build.ps1 -Runtime win-arm64
#>
param(
    [string]$Runtime = 'win-x64',
    [switch]$Zip
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out  = Join-Path $root 'publish'

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { throw 'The .NET 10 SDK is required: https://dotnet.microsoft.com/download/dotnet/10.0' }

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
& $dotnet publish (Join-Path $root 'src\Island.csproj') -c Release -r $Runtime --self-contained true -o $out -nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

Copy-Item (Join-Path $root 'uninstall.ps1') $out
Write-Host "Built: $out\Island.exe" -ForegroundColor Green

if ($Zip) {
    $z = Join-Path $root "IslandDock-$Runtime.zip"
    if (Test-Path $z) { Remove-Item $z }
    Compress-Archive -Path (Join-Path $out '*') -DestinationPath $z
    Write-Host "Zipped: $z" -ForegroundColor Green
}

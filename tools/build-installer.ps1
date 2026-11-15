# Baut die Setup-EXE: self-contained Release-Build (win-x64, .NET-Runtime eingebettet) + Inno Setup 6.
# Ergebnis: artifacts\DeskShades-Setup-<Version>.exe
# Voraussetzung: .NET 10 SDK und Inno Setup 6 (z.B. winget install JRSoftware.InnoSetup).
param(
    [string]$Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\DeskShades\DeskShades.csproj'
$publishDir = Join-Path $root 'artifacts\publish'
$outputDir = Join-Path $root 'artifacts'

$version = ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw "Version in $project nicht gefunden" }

$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) nicht gefunden – winget install JRSoftware.InnoSetup' }

Write-Host "DeskShades $version veröffentlichen ..."
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
# DeskShadesLocalCopy=false: keine Kopie in einen lokalen Programmordner (falls lokal eingerichtet)
dotnet publish $project -c $Configuration -r win-x64 --self-contained true -o $publishDir `
    -p:DeskShadesLocalCopy=false -p:PublishReadyToRun=false
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish fehlgeschlagen' }

# Touch-Portal-Paket entsteht beim Build des Plugins – ins Setup mitnehmen
$tpp = Get-ChildItem (Join-Path $root "src\DeskShades.TouchPortal\bin\$Configuration") -Recurse -Filter 'DeskShades.tpp' |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if (-not $tpp) { throw 'DeskShades.tpp nicht gefunden' }
Copy-Item $tpp.FullName $publishDir

Write-Host 'Setup bauen ...'
& $iscc "/DAppVersion=$version" "/DPublishDir=$publishDir" "/DOutputDir=$outputDir" (Join-Path $root 'installer\DeskShades.iss')
if ($LASTEXITCODE -ne 0) { throw 'ISCC fehlgeschlagen' }

$setup = Join-Path $outputDir "DeskShades-Setup-$version.exe"
Write-Host "Fertig: $setup ($([math]::Round((Get-Item $setup).Length / 1MB, 1)) MB)"

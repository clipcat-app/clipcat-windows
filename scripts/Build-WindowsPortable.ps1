param(
    [Parameter(Mandatory = $false)]
    [string]$Version = "1.0.0-local"
)

$ErrorActionPreference = "Stop"

$projectRoot = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $projectRoot "artifacts\tmp\portable-publish\win-x64"
$portableDir = Join-Path $projectRoot "artifacts\portable"
$portableZip = Join-Path $portableDir "Clipcat-win-x64-portable-$Version.zip"

if (Test-Path $publishDir) {
    Remove-Item $publishDir -Recurse -Force
}

$tmpRoot = Join-Path $projectRoot "artifacts\tmp"
if (Test-Path $tmpRoot) {
    Remove-Item $tmpRoot -Recurse -Force
}

if (Test-Path $portableZip) {
    Remove-Item $portableZip -Force
}

New-Item -ItemType Directory -Path $publishDir -Force | Out-Null
New-Item -ItemType Directory -Path $portableDir -Force | Out-Null

Push-Location $projectRoot
try {
    dotnet publish .\Clipcat.csproj -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true /p:DebugType=None /p:DebugSymbols=false -o $publishDir

    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed"
    }

    Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $portableZip -Force
}
finally {
    Pop-Location

    if (Test-Path $tmpRoot) {
        Remove-Item $tmpRoot -Recurse -Force
    }
}

Write-Host "Portable package created at: $portableZip"

param(
    [Parameter(Mandatory = $false)]
    [string]$Version = "1.0.0-local"
)

$ErrorActionPreference = "Stop"

function Resolve-IsccPath {
    if ($env:ISCC_PATH -and (Test-Path $env:ISCC_PATH)) {
        return $env:ISCC_PATH
    }

    $localAppDataPath = Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"
    if (Test-Path $localAppDataPath) {
        return $localAppDataPath
    }

    $localAppDataLegacyPath = Join-Path $env:LOCALAPPDATA "Programs\Inno Setup\ISCC.exe"
    if (Test-Path $localAppDataLegacyPath) {
        return $localAppDataLegacyPath
    }

    $defaultPath = "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
    if (Test-Path $defaultPath) {
        return $defaultPath
    }

    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command -and $command.Source) {
        return $command.Source
    }

    throw "Inno Setup compiler (ISCC.exe) was not found. Install Inno Setup 6 or set ISCC_PATH."
}

$projectRoot = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $projectRoot "artifacts\publish\win-x64"
$installerDir = Join-Path $projectRoot "artifacts\installer"
$issFile = Join-Path $projectRoot "installer\Clipcat.iss"
$isccPath = Resolve-IsccPath

if (Test-Path $publishDir) {
    Remove-Item $publishDir -Recurse -Force
}

New-Item -ItemType Directory -Path $publishDir -Force | Out-Null
New-Item -ItemType Directory -Path $installerDir -Force | Out-Null

Push-Location $projectRoot
try {
    dotnet publish .\Clipcat.csproj -c Release -r win-x64 --self-contained true /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true /p:DebugType=None /p:DebugSymbols=false -o $publishDir

    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed"
    }

    & $isccPath "/DMyAppVersion=$Version" "/DSourceDir=$publishDir" "/DOutputDir=$installerDir" $issFile

    if ($LASTEXITCODE -ne 0) {
        throw "Inno Setup compilation failed"
    }
}
finally {
    Pop-Location
}

Write-Host "Installer package created in: $installerDir"

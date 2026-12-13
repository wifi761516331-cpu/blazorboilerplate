# Pack module: build and copy to modules/installed/{id}/{version}/
# Usage: powershell -File scripts\build-module.ps1 -Module Platform.Tasks\Platform.Tasks
param(
    [Parameter(Mandatory = $true)]
    [string]$Module,
    [string]$Configuration = "Debug"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$moduleDir = Join-Path $root "src\Modules\$Module"

if (-not (Test-Path $moduleDir)) {
    Write-Error "Module directory not found: $moduleDir"
}

$manifestPath = Join-Path $moduleDir "manifest.json"
if (-not (Test-Path $manifestPath)) {
    Write-Error "manifest.json not found: $manifestPath"
}
$manifest = Get-Content $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
$targetDir = Join-Path $root "modules\installed\$($manifest.id)\$($manifest.version)"

Write-Host "Building module $Module ($Configuration)..." -ForegroundColor Cyan
dotnet build $moduleDir -c $Configuration -p:CopyLocalLockFileAssemblies=true --nologo -v q
if ($LASTEXITCODE -ne 0) { Write-Error "Build failed" }

New-Item -ItemType Directory -Force -Path $targetDir | Out-Null

$buildDir = Join-Path $moduleDir "bin\$Configuration\net10.0"
$hostSharedPattern = "^(BlazorBoilerplate\.|System\.|Microsoft\.|netstandard|mscorlib|Npgsql|MySql|SQLite|e_sqlite3|Azure\.|BouncyCastle|Google\.|K4os\.|ZstdSharp|Mono\.|Humanizer|AntDesign|OneOf|Newtonsoft)"
$backendFiles = Get-ChildItem -Path $buildDir -File | Where-Object {
    ($_.Extension -in @(".dll", ".pdb", ".json")) -and ($_.BaseName -notmatch $hostSharedPattern)
}
foreach ($f in $backendFiles) {
    Copy-Item -LiteralPath $f.FullName -Destination $targetDir -Force
}
Copy-Item -LiteralPath $manifestPath -Destination $targetDir -Force

# Module-owned localization packs (localization/*.json)
$locDir = Join-Path $moduleDir "localization"
if (Test-Path $locDir) {
    Copy-Item -Path $locDir -Destination $targetDir -Recurse -Force
}

# Paired web RCL ({Module}.Web)
$webDir = Join-Path $root "src\Modules\$Module.Web"
if (Test-Path $webDir) {
    Write-Host "Building web RCL $Module.Web ($Configuration)..." -ForegroundColor Cyan
    dotnet build $webDir -c $Configuration --nologo -v q
    if ($LASTEXITCODE -ne 0) { Write-Error "Web build failed" }
    $feBuildDir = Join-Path $webDir "bin\$Configuration\net10.0"
    $feFiles = Get-ChildItem -Path $feBuildDir -Filter "*.dll" -File | Where-Object {
        $_.BaseName -notmatch $hostSharedPattern
    }
    foreach ($f in $feFiles) {
        Copy-Item -LiteralPath $f.FullName -Destination $targetDir -Force
    }
    Write-Host "Web RCL packed." -ForegroundColor Green

    # Module-owned static assets (assets/**: css, images, flags) served by /_modules/assets/{id}/**
    $assetsDir = Join-Path $webDir "assets"
    if (Test-Path $assetsDir) {
        Copy-Item -Path $assetsDir -Destination $targetDir -Recurse -Force
        Write-Host "Web assets packed." -ForegroundColor Green
    }
}

Write-Host "Module packed to: $targetDir" -ForegroundColor Green

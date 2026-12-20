# Clean old outputs and pack all modules (or a specific module) into modules/installed/{id}/{version}/
# 跨平台脚本：Windows PowerShell 5.1 与 Linux/macOS PowerShell 7 均可执行（Docker 构建走 pwsh）。
# Usage:
#   powershell -File scripts\build-module.ps1                       # Clean modules/installed & repack ALL modules (Debug)
#   powershell -File scripts\build-module.ps1 -Configuration Release # Clean & repack ALL modules (Release)
#   powershell -File scripts\build-module.ps1 -Module tasks          # Clean & repack single module by id or relative path
param(
    [string]$Module = "",
    [string]$Configuration = "Debug",
    [switch]$NoClean
)

$ErrorActionPreference = "Stop"
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$root = Split-Path -Parent $PSScriptRoot
$srcModulesRoot = Join-Path (Join-Path $root "src") "Modules"
$installedRoot = Join-Path (Join-Path $root "modules") "installed"

$hostSharedPattern = "^(BlazorBoilerplate\.|System\.|Microsoft\.|netstandard|mscorlib|Npgsql|MySql|SQLite|e_sqlite3|Azure\.|BouncyCastle|Google\.|K4os\.|ZstdSharp|Mono\.|Humanizer|AntDesign|OneOf|Newtonsoft)"

# Discover all modules under src/Modules that have a manifest.json (excluding bin/obj)
# 正则同时兼容 Windows(\) 与 Linux(/) 路径分隔符
$allManifests = Get-ChildItem -Path $srcModulesRoot -Filter "manifest.json" -Recurse -File |
    Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
    ForEach-Object {
        $m = Get-Content $_.FullName -Raw -Encoding UTF8 | ConvertFrom-Json
        $dir = $_.DirectoryName
        $rel = $dir.Substring($srcModulesRoot.Length).TrimStart('\', '/')
        [PSCustomObject]@{
            Id           = [string]$m.id
            Version      = [string]$m.version
            DisplayName  = [string]$m.displayName
            DisplayOrder = if ($null -ne $m.displayOrder) { [int]$m.displayOrder } else { 0 }
            FrontendAsm  = [string]$m.frontendAssembly
            ManifestPath = $_.FullName
            ModuleDir    = $dir
            RelPath      = $rel
        }
    } | Sort-Object DisplayOrder, Id

if (-not $allManifests -or $allManifests.Count -eq 0) {
    Write-Error "No modules with manifest.json found under $srcModulesRoot"
}

# Filter if -Module was explicitly provided (supports module id like 'tasks' or relative path like 'Platform.Tasks\Platform.Tasks')
if (-not [string]::IsNullOrWhiteSpace($Module)) {
    $norm = $Module.Trim().Replace('/', '\')
    $targets = @($allManifests | Where-Object {
        $_.Id -ieq $norm -or $_.RelPath -ieq $norm -or (Split-Path $_.RelPath -Leaf) -ieq $norm
    })
    if ($targets.Count -eq 0) {
        Write-Error "Module not found: $Module (available ids: $(($allManifests.Id) -join ', '))"
    }
}
else {
    $targets = @($allManifests)
}

# Clean old packed outputs
if (-not $NoClean) {
    if ([string]::IsNullOrWhiteSpace($Module)) {
        if (Test-Path $installedRoot) {
            Write-Host "Cleaning old packed modules in $installedRoot ..." -ForegroundColor Yellow
            Get-ChildItem -LiteralPath $installedRoot -Force | ForEach-Object {
                Remove-Item -LiteralPath $_.FullName -Recurse -Force
            }
        }
    }
    else {
        foreach ($t in $targets) {
            $oldDir = Join-Path $installedRoot $t.Id
            if (Test-Path $oldDir) {
                Write-Host "Cleaning old output for $($t.Id) ..." -ForegroundColor Yellow
                Remove-Item -LiteralPath $oldDir -Recurse -Force
            }
        }
    }
}

Write-Host "Packing $($targets.Count) module(s) ($Configuration)..." -ForegroundColor Cyan

$index = 0
foreach ($mod in $targets) {
    $index++
    $targetDir = Join-Path (Join-Path $installedRoot $mod.Id) $mod.Version
    Write-Host "[$index/$($targets.Count)] Building $($mod.RelPath) ($($mod.Id) v$($mod.Version))..." -ForegroundColor Cyan

    dotnet build $mod.ModuleDir -c $Configuration -p:CopyLocalLockFileAssemblies=true --nologo -v q
    if ($LASTEXITCODE -ne 0) { Write-Error "Backend build failed for $($mod.RelPath)" }

    New-Item -ItemType Directory -Force -Path $targetDir | Out-Null

    $buildDir = Join-Path (Join-Path (Join-Path $mod.ModuleDir "bin") $Configuration) "net10.0"
    $backendFiles = Get-ChildItem -Path $buildDir -File | Where-Object {
        ($_.Extension -in @(".dll", ".pdb", ".json")) -and ($_.BaseName -notmatch $hostSharedPattern)
    }
    foreach ($f in $backendFiles) {
        Copy-Item -LiteralPath $f.FullName -Destination $targetDir -Force
    }
    Copy-Item -LiteralPath $mod.ManifestPath -Destination $targetDir -Force

    # Module-owned localization packs (localization/*.json)
    $locDir = Join-Path $mod.ModuleDir "localization"
    if (Test-Path $locDir) {
        Copy-Item -Path $locDir -Destination $targetDir -Recurse -Force
    }

    # Paired web RCL ({Module}.Web)
    $webDir = "$($mod.ModuleDir).Web"
    if (Test-Path $webDir) {
        dotnet build $webDir -c $Configuration --nologo -v q
        if ($LASTEXITCODE -ne 0) { Write-Error "Web RCL build failed for $($mod.RelPath).Web" }

        $feBuildDir = Join-Path (Join-Path (Join-Path $webDir "bin") $Configuration) "net10.0"
        $feFiles = Get-ChildItem -Path $feBuildDir -Filter "*.dll" -File | Where-Object {
            $_.BaseName -notmatch $hostSharedPattern
        }
        foreach ($f in $feFiles) {
            Copy-Item -LiteralPath $f.FullName -Destination $targetDir -Force
        }

        # Module-owned static assets (assets/**: css, images, flags) served by /_modules/assets/{id}/**
        $assetsDir = Join-Path $webDir "assets"
        if (Test-Path $assetsDir) {
            Copy-Item -Path $assetsDir -Destination $targetDir -Recurse -Force
        }
        # Module Razor scoped CSS bundle (*.bundle.scp.css -> assets/module-{id}.scoped.css)
        $webProjName = Split-Path -Leaf $webDir
        $scopedBundle = Join-Path $webDir "obj\$Configuration\$tfm\scopedcss\projectbundle\$webProjName.bundle.scp.css"
        if (Test-Path $scopedBundle) {
            $destAssetsDir = Join-Path $targetDir "assets"
            New-Item -ItemType Directory -Force -Path $destAssetsDir | Out-Null
            Copy-Item -LiteralPath $scopedBundle -Destination (Join-Path $destAssetsDir "module-$id.scoped.css") -Force
        }
    }

    Write-Host "  -> Packed to $targetDir" -ForegroundColor Green
}

$sw.Stop()
Write-Host ("All {0} module(s) cleaned and packed successfully in {1:N1}s." -f $targets.Count, $sw.Elapsed.TotalSeconds) -ForegroundColor Green

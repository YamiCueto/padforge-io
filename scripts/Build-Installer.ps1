param(
    [string]$Version = "1.0.0-beta.2",
    [string]$PublishRoot = (Join-Path $env:TEMP "padforge-release-1.0.0-beta.2"),
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$publishDir = Join-Path $PublishRoot "publish\$Runtime"
$artifactsDir = Join-Path $PublishRoot "artifacts"
$issPath = Join-Path $repoRoot "installer\PadForge.iss"

if (-not (Test-Path (Join-Path $publishDir "PadForge.Desktop.exe"))) {
    throw "Publish directory missing PadForge.Desktop.exe: $publishDir. Run scripts/Publish-Release.ps1 first."
}

$isccCandidates = @(
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe",
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
)
$iscc = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    $cmd = Get-Command iscc -ErrorAction SilentlyContinue
    if ($cmd) { $iscc = $cmd.Source }
}

if (-not $iscc) {
    Write-Error "Inno Setup 6 (ISCC.exe) no está instalado. Instálalo manualmente (p. ej. 'winget install JRSoftware.InnoSetup') y vuelve a ejecutar este script."
    exit 2
}

& $iscc "/DAppVersion=$Version" "/DPublishDir=$publishDir" "/DOutputDir=$artifactsDir" $issPath
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$setupName = "PADFORGE-Setup-$Version-x64.exe"
$setupPath = Join-Path $artifactsDir $setupName
if (-not (Test-Path $setupPath)) {
    throw "Expected installer not produced: $setupPath"
}

$hash = (Get-FileHash -Path $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
$size = (Get-Item $setupPath).Length
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$sumsPath = Join-Path $artifactsDir "SHA256SUMS.txt"
$existingSums = if (Test-Path $sumsPath) { (Get-Content $sumsPath) | Where-Object { $_ -notmatch [regex]::Escape($setupName) } } else { @() }
$newSums = @($existingSums) + "$hash  $setupName"
[System.IO.File]::WriteAllText($sumsPath, (($newSums -join "`r`n") + "`r`n"), $utf8NoBom)

$manifestPath = Join-Path $artifactsDir "release-manifest.json"
if (Test-Path $manifestPath) {
    $manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
    $list = @($manifest.artifacts | Where-Object { $_.fileName -ne $setupName })
    $list += [pscustomobject]@{
        fileName = $setupName
        kind = "inno-setup-installer"
        version = $Version
        sizeBytes = $size
        sha256 = $hash
        signed = $false
    }
    $manifest.artifacts = $list
    [System.IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 6), $utf8NoBom)
}

Write-Host "INSTALLER_OK=$setupPath"
Write-Host "SHA256=$hash"

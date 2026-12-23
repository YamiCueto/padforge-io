param(
    [string]$Version = "1.0.0-beta.2",
    [string]$OutputRoot = (Join-Path $env:TEMP "padforge-release-1.0.0-beta.2"),
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$CreatePortableZip
)

$ErrorActionPreference = "Stop"
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$publishDir = Join-Path $OutputRoot "publish\$Runtime"
$probeOutDir = Join-Path $publishDir "tools\PadForge.IsolationProbe"
$seedDir = Join-Path $publishDir "seed-profiles"
$artifactsDir = Join-Path $OutputRoot "artifacts"

if (Test-Path $publishDir) {
    Remove-Item -Path $publishDir -Recurse -Force
}

New-Item -ItemType Directory -Path $publishDir -Force | Out-Null
New-Item -ItemType Directory -Path $probeOutDir -Force | Out-Null
New-Item -ItemType Directory -Path $seedDir -Force | Out-Null
New-Item -ItemType Directory -Path $artifactsDir -Force | Out-Null

Write-Host "Publishing PadForge.Desktop ($Configuration, $Runtime, self-contained, no trim, no single-file)..."
dotnet publish (Join-Path $repoRoot "src\PadForge.Desktop\PadForge.Desktop.csproj") `
    --configuration $Configuration `
    --runtime $Runtime `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:PublishTrimmed=false `
    -p:Version=$Version `
    -p:InformationalVersion=$Version `
    --output $publishDir

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Publishing PadForge.IsolationProbe ($Configuration, $Runtime, self-contained, no trim, no single-file)..."
dotnet publish (Join-Path $repoRoot "tools\PadForge.IsolationProbe\PadForge.IsolationProbe.csproj") `
    --configuration $Configuration `
    --runtime $Runtime `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:PublishTrimmed=false `
    -p:Version=$Version `
    -p:InformationalVersion=$Version `
    --output $probeOutDir

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$dataFrogSrc = Join-Path $repoRoot "profiles\data-frog-s80-efootball.json"
if (-not (Test-Path $dataFrogSrc)) {
    throw "Missing required factory profile: $dataFrogSrc"
}
Copy-Item -Path $dataFrogSrc -Destination (Join-Path $seedDir "data-frog-s80-efootball.json") -Force

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$factorySeeds = @{
    "predeterminado.json" = @{
        profileId = "predeterminado"
        name = "Predeterminado"
        targetDeviceKey = ""
        buttonRules = @()
        triggerRules = @()
    }
    "xbox-estandar.json" = @{
        profileId = "xbox-estandar"
        name = "Xbox estándar"
        targetDeviceKey = ""
        buttonRules = @()
        triggerRules = @()
    }
    "playstation-clasico.json" = @{
        profileId = "playstation-clasico"
        name = "PlayStation clásico"
        targetDeviceKey = ""
        buttonRules = @()
        triggerRules = @()
    }
    "efootball-personalizado.json" = @{
        profileId = "efootball-personalizado"
        name = "eFootball personalizado"
        targetDeviceKey = ""
        buttonRules = @(
            @{ source = "X"; target = "Y" },
            @{ source = "Y"; target = "X" }
        )
        triggerRules = @()
    }
}

foreach ($entry in $factorySeeds.GetEnumerator()) {
    $json = $entry.Value | ConvertTo-Json -Depth 5
    [System.IO.File]::WriteAllText((Join-Path $seedDir $entry.Key), $json, $utf8NoBom)
}

Copy-Item -Path (Join-Path $repoRoot "THIRD-PARTY-NOTICES.md") -Destination (Join-Path $publishDir "THIRD-PARTY-NOTICES.md") -Force
Copy-Item -Path (Join-Path $repoRoot "docs\INSTALLATION.md") -Destination (Join-Path $publishDir "INSTALLATION.md") -Force

$forbidden = Get-ChildItem -Path $publishDir -Recurse -File | Where-Object {
    $_.Name -match 'device-preferences|isolation-recovery|simulated-default|\.jsonl$|UnitTests|IntegrationTests'
}
if ($forbidden) {
    throw "Forbidden dev/private files found in publish output: $($forbidden.FullName -join ', ')"
}

$manifestItems = @()
$hashLines = @()

if ($CreatePortableZip) {
    $zipName = "PADFORGE-Portable-$Version-x64.zip"
    $zipPath = Join-Path $artifactsDir $zipName
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Compress-Archive -Path (Join-Path $publishDir "*") -DestinationPath $zipPath -CompressionLevel Optimal
    $zipFile = Get-Item $zipPath
    $zipHash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $hashLines += "$zipHash  $zipName"
    $manifestItems += @{
        fileName = $zipName
        kind = "portable-zip"
        version = $Version
        sizeBytes = $zipFile.Length
        sha256 = $zipHash
        signed = $false
    }
}

$desktopExe = Get-Item (Join-Path $publishDir "PadForge.Desktop.exe")
$probeExe = Get-Item (Join-Path $probeOutDir "PadForge.IsolationProbe.exe")
foreach ($bin in @($desktopExe, $probeExe)) {
    $rel = $bin.FullName.Substring($publishDir.Length).TrimStart('\')
    $hash = (Get-FileHash -Path $bin.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $hashLines += "$hash  publish/$Runtime/$($rel -replace '\\','/')"
    $manifestItems += @{
        fileName = $rel
        kind = "executable"
        version = $Version
        sizeBytes = $bin.Length
        sha256 = $hash
        signed = $false
    }
}

$sumsPath = Join-Path $artifactsDir "SHA256SUMS.txt"
[System.IO.File]::WriteAllText($sumsPath, (($hashLines -join "`r`n") + "`r`n"), $utf8NoBom)

$manifest = @{
    product = "PADFORGE"
    version = $Version
    runtime = $Runtime
    configuration = $Configuration
    selfContained = $true
    trimmed = $false
    singleFile = $false
    authenticodeSigned = $false
    generatedUtc = [DateTimeOffset]::UtcNow.ToString("o")
    artifacts = $manifestItems
}
$manifestPath = Join-Path $artifactsDir "release-manifest.json"
[System.IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 6), $utf8NoBom)

Write-Host "PUBLISH_OK=$publishDir"
Write-Host "ARTIFACTS_OK=$artifactsDir"

$ErrorActionPreference = 'Stop'
$workspace = Split-Path -Parent $PSScriptRoot
$dll = Join-Path $workspace 'src\ProbablyStolenWorkshopUploader\bin\Release\netstandard2.1\ProbablyStolenWorkshopUploader.dll'
if (!(Test-Path -LiteralPath $dll)) { throw 'Build Release first.' }
$manifest = [xml](Get-Content -LiteralPath (Join-Path $workspace 'manifest.xml') -Raw)
$version = [string]$manifest.Mod.ModVersion
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid package version.' }
$assemblies = @($manifest.Mod.Assemblies.Assembly | ForEach-Object { [string]$_ })
$stage = Join-Path $workspace ('out\package-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$modStage = Join-Path $stage 'ProbablyStolenWorkshopUploader'
$sourceStage = Join-Path $stage 'ProbablyStolenWorkshopUploader-source'
$packages = Join-Path $workspace 'packages'
New-Item -ItemType Directory -Path $modStage, $sourceStage, $packages -Force | Out-Null
foreach ($assembly in $assemblies) {
    if ([IO.Path]::GetFileName($assembly) -ne $assembly) { throw 'Invalid assembly path.' }
    Copy-Item -LiteralPath (Join-Path (Split-Path -Parent $dll) $assembly) -Destination (Join-Path $modStage $assembly)
}
foreach ($name in @('manifest.xml', 'README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md')) {
    Copy-Item -LiteralPath (Join-Path $workspace $name) -Destination (Join-Path $modStage $name)
}
foreach ($name in @('manifest.xml', 'README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'AGENT.md', '.gitignore')) {
    Copy-Item -LiteralPath (Join-Path $workspace $name) -Destination (Join-Path $sourceStage $name)
}
foreach ($resource in @('licenses', 'docs')) {
    Copy-Item -LiteralPath (Join-Path $workspace $resource) -Destination (Join-Path $modStage $resource) -Recurse
    Copy-Item -LiteralPath (Join-Path $workspace $resource) -Destination (Join-Path $sourceStage $resource) -Recurse
}
foreach ($directory in @('src', 'tests', 'scripts')) {
    $sourceRoot = Join-Path $workspace $directory
    foreach ($file in Get-ChildItem -LiteralPath $sourceRoot -Recurse -File) {
        $relative = $file.FullName.Substring($workspace.Length).TrimStart('\')
        if ($relative -match '(^|\\)(bin|obj)(\\|$)') { continue }
        $destination = Join-Path $sourceStage $relative
        New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $destination
    }
}
$binaryZip = Join-Path $packages "ProbablyStolenWorkshopUploader-$version.zip"
$sourceZip = Join-Path $packages "ProbablyStolenWorkshopUploader-$version-source.zip"
Compress-Archive -LiteralPath $modStage -DestinationPath $binaryZip -Force
Compress-Archive -LiteralPath $sourceStage -DestinationPath $sourceZip -Force
Write-Output "Binary=$binaryZip"
Write-Output "Source=$sourceZip"

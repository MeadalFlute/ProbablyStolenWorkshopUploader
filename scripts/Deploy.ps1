param([string]$GameDir = 'E:\SteamLibrary\steamapps\common\Probably Stolen')
$ErrorActionPreference = 'Stop'
$workspace = Split-Path -Parent $PSScriptRoot
$GameDir = (Resolve-Path -LiteralPath $GameDir).Path
$managed = Join-Path $GameDir 'Probably Stolen_Data\Managed'
if (!(Test-Path -LiteralPath (Join-Path $managed 'Assembly-CSharp.dll')) -or
    (Test-Path -LiteralPath (Join-Path $GameDir 'GameAssembly.dll'))) {
    throw 'Only the Mono full release is supported.'
}
$dll = Join-Path $workspace 'src\ProbablyStolenWorkshopUploader\bin\Release\netstandard2.1\ProbablyStolenWorkshopUploader.dll'
if (!(Test-Path -LiteralPath $dll)) { throw 'Build Release first.' }
$manifest = [xml](Get-Content -LiteralPath (Join-Path $workspace 'manifest.xml') -Raw)
$assemblies = @($manifest.Mod.Assemblies.Assembly | ForEach-Object { [string]$_ })
$documents = @('manifest.xml', 'README.md', 'LICENSE', 'THIRD-PARTY-NOTICES.md')
foreach ($assembly in $assemblies) {
    if ([IO.Path]::GetFileName($assembly) -ne $assembly -or
        !(Test-Path -LiteralPath (Join-Path (Split-Path -Parent $dll) $assembly))) {
        throw "Missing or invalid manifest assembly: $assembly"
    }
}
$target = Join-Path $GameDir 'Mods\ProbablyStolenWorkshopUploader'
$save = Join-Path ([Environment]::GetFolderPath('UserProfile')) 'AppData\LocalLow\Questing Goose Studio\Probably Stolen'
$backup = Join-Path $workspace ('out\deploy-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
function Read-Hashes([string]$root) {
    if (!(Test-Path -LiteralPath $root)) { return @() }
    @(Get-ChildItem -LiteralPath $root -File -Recurse | ForEach-Object {
        [pscustomobject]@{ Path = $_.FullName; Hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
    })
}
foreach ($gameProcess in Get-Process -ErrorAction SilentlyContinue) {
    if ($gameProcess.Path -eq (Join-Path $GameDir 'Probably Stolen.exe') -or
        (!$gameProcess.Path -and $gameProcess.ProcessName -eq 'Probably Stolen')) {
        Stop-Process -Id $gameProcess.Id -Force
        if (!$gameProcess.WaitForExit(10000)) { throw 'Game did not stop.' }
    }
}
$preserved = @()
$preserved += @(Read-Hashes $save)
$preserved += @(Read-Hashes $managed)
$preserved += @(Read-Hashes (Join-Path $GameDir 'Mods') |
    Where-Object { !$_.Path.StartsWith($target + '\', [StringComparison]::OrdinalIgnoreCase) })
$replaced = @($assemblies + $documents | ForEach-Object { Join-Path $target $_ })
foreach ($resource in @('licenses', 'docs')) {
    $resourceSource = Join-Path $workspace $resource
    $replaced += @(Get-ChildItem -LiteralPath $resourceSource -File -Recurse | ForEach-Object {
        Join-Path (Join-Path $target $resource) $_.FullName.Substring($resourceSource.Length).TrimStart('\')
    })
}
$preserved += @(Read-Hashes $target | Where-Object { $_.Path -notin $replaced })
New-Item -ItemType Directory -Path $backup | Out-Null
if (Test-Path -LiteralPath $target) { Copy-Item -LiteralPath $target -Destination (Join-Path $backup 'previous-mod') -Recurse }
New-Item -ItemType Directory -Path (Join-Path $target 'Textures') -Force | Out-Null
New-Item -ItemType Directory -Path $target -Force | Out-Null
foreach ($assembly in $assemblies) {
    Copy-Item -LiteralPath (Join-Path (Split-Path -Parent $dll) $assembly) -Destination (Join-Path $target $assembly) -Force
}
foreach ($name in $documents) {
    Copy-Item -LiteralPath (Join-Path $workspace $name) -Destination (Join-Path $target $name) -Force
}
# The game only loads <mod>/preview.png (hardcoded in ModUIManager.GetLocalPreview),
# so keep a JPG source in the repo and convert it during deploy.
$preview = Join-Path $workspace 'preview.png'
if (Test-Path -LiteralPath $preview) {
    Copy-Item -LiteralPath $preview -Destination (Join-Path $target 'preview.png') -Force
}
foreach ($resource in @('licenses', 'docs')) {
    $resourceSource = Join-Path $workspace $resource
    foreach ($file in Get-ChildItem -LiteralPath $resourceSource -File -Recurse) {
        $destination = Join-Path (Join-Path $target $resource) $file.FullName.Substring($resourceSource.Length).TrimStart('\')
        New-Item -ItemType Directory -Path (Split-Path -Parent $destination) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $destination -Force
    }
}
foreach ($entry in $preserved) {
    if ((Get-FileHash -LiteralPath $entry.Path -Algorithm SHA256).Hash -ne $entry.Hash) {
        throw "Unexpected modification: $($entry.Path)"
    }
}
$hash = (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash
if ((Get-FileHash -LiteralPath (Join-Path $target 'ProbablyStolenWorkshopUploader.dll') -Algorithm SHA256).Hash -ne $hash) {
    throw 'Deployed hash mismatch.'
}
$assemblyHashes = @($assemblies | ForEach-Object {
    $sourceHash = (Get-FileHash -LiteralPath (Join-Path (Split-Path -Parent $dll) $_) -Algorithm SHA256).Hash
    if ((Get-FileHash -LiteralPath (Join-Path $target $_) -Algorithm SHA256).Hash -ne $sourceHash) {
        throw "Deployed assembly hash mismatch: $_"
    }
    [pscustomobject]@{ Assembly = $_; SHA256 = $sourceHash }
})
[ordered]@{
    Version = [string]$manifest.Mod.ModVersion; GameDirectory = $GameDir; Target = $target; DLLSHA256 = $hash
    Assemblies = $assemblyHashes
    Timestamp = (Get-Date).ToString('o'); GameStarted = $false; InGameValidated = $false
    GameAssemblySHA256 = (Get-FileHash -LiteralPath (Join-Path $managed 'Assembly-CSharp.dll') -Algorithm SHA256).Hash
    ExistingFilesPreserved = $preserved.Count; PreservedFiles = $preserved
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $backup 'deployment.json') -Encoding UTF8
Write-Output "Deployed=$target"
Write-Output "Record=$backup"
Write-Output "DLLSHA256=$hash"
Write-Output "PreservedFiles=$($preserved.Count)"
Write-Output 'GameStarted=False'

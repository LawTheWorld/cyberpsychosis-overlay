<#
.SYNOPSIS
  Builds the portable Windows release: self-contained single-file exe + audio library, zipped, with SHA-256.
.EXAMPLE
  ./scripts/publish.ps1                      # version from Directory.Build.props, output to ./artifacts/release
  ./scripts/publish.ps1 -OutDir D:\out
#>
param(
    [string]$OutDir = (Join-Path $PSScriptRoot '..\artifacts\release'),
    [string]$Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { throw 'Version not found in Directory.Build.props' }

$name = "CYBERPSYCHOSIS-v$version-win-x64"
$OutDir = [IO.Path]::GetFullPath($OutDir)
$stage = Join-Path $OutDir $name
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force $stage | Out-Null

# Single-file, self-contained, no trimming (WPF and COM interop are not trim-safe). Native WPF libraries are
# embedded and extracted on first start. The audio library stays as loose files next to the exe.
dotnet publish (Join-Path $root 'src\Cyberpsychosis.App') -c $Configuration -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:PublishTrimmed=false -p:DebugType=none -p:DebugSymbols=false -o $stage -nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

Copy-Item (Join-Path $root 'packaging\README-FIRST.txt') $stage
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') $stage
if (Test-Path (Join-Path $root 'LICENSE')) { Copy-Item (Join-Path $root 'LICENSE') $stage }

# Sanity: everything the app loads at run time must be present.
$wav = (Get-ChildItem (Join-Path $stage 'audio\library\*.wav')).Count
if (-not (Test-Path (Join-Path $stage 'Cyberpsychosis.exe'))) { throw 'exe missing' }
if (-not (Test-Path (Join-Path $stage 'audio\library\pack.json')) -or $wav -lt 100) { throw "audio library incomplete ($wav wav)" }
$library = Join-Path $stage 'audio\library'
$approvals = (Get-Content (Join-Path $library 'approved-effects.json') -Raw | ConvertFrom-Json).candidates
$families = (Get-Content (Join-Path $library 'pack.json') -Raw | ConvertFrom-Json).families
foreach ($entry in $approvals) {
    if ([IO.Path]::GetFileName($entry.wav) -cne $entry.wav) { throw "Invalid asset name for $($entry.effect)" }
    $path = Join-Path $library $entry.wav
    $family = @($families | Where-Object id -CEQ $entry.cue)
    if ($entry.status -cne 'APPROVED') {
        if ((Test-Path -LiteralPath $path) -or $family.Count) { throw "Unapproved effect sound staged: $($entry.effect)" }
        continue
    }
    if ($family.Count -ne 1 -or $family[0].files.Count -ne 1 -or $family[0].files[0] -cne $entry.wav -or
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $entry.wavSha256) {
        throw "Approved effect cue or checksum mismatch: $($entry.effect)"
    }
}
# Ambient soundtrack: every band marked APPROVED must ship its file; nothing unapproved may ship.
$ambientJson = Join-Path $stage 'audio\ambient\ambient.json'
if (-not (Test-Path $ambientJson)) { throw 'ambient manifest missing' }
$ambient = (Get-Content $ambientJson -Raw -Encoding UTF8 | ConvertFrom-Json).bands
foreach ($b in $ambient) {
    if ($b.status -eq 'APPROVED' -and -not (Test-Path (Join-Path $stage "audio\ambient\$($b.file)"))) { throw "approved ambient band $($b.band) file missing" }
}
$shipped = Get-ChildItem (Join-Path $stage 'audio\ambient') -Include *.flac,*.wav -Recurse | ForEach-Object Name
$approved = @($ambient | Where-Object { $_.status -eq 'APPROVED' } | ForEach-Object file)
foreach ($f in $shipped) { if ($approved -notcontains $f) { throw "unapproved ambient file in package: $f" } }
# User data must never be packaged (music, playlists, settings live in %APPDATA%).
if (Get-ChildItem $stage -Recurse -Include *.mp3,*.ogg,*.m4a,playlists -ErrorAction SilentlyContinue) { throw 'unexpected user/media files in package' }
$loose = Get-ChildItem $stage -Filter *.dll
if ($loose) { throw "unexpected loose DLLs: $($loose.Name -join ', ')" }

$zip = Join-Path $OutDir "$name.zip"
if (Test-Path $zip) { Remove-Item -Force $zip }
Compress-Archive -Path $stage -DestinationPath $zip -CompressionLevel Optimal
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $name.zip" | Set-Content -Encoding ascii (Join-Path $OutDir "$name.zip.sha256")
$exeHash = (Get-FileHash (Join-Path $stage 'Cyberpsychosis.exe') -Algorithm SHA256).Hash.ToLowerInvariant()
"$exeHash  Cyberpsychosis.exe" | Set-Content -Encoding ascii (Join-Path $OutDir "$name.exe.sha256")

Write-Host "Package: $zip ($([math]::Round((Get-Item $zip).Length / 1MB, 1)) MB)"
Write-Host "SHA-256: $hash"
Write-Host "Folder:  $stage ($wav library files, $($shipped.Count) ambient tracks)"

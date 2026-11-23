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
Write-Host "Folder:  $stage ($wav audio files)"

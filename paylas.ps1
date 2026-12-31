# =============================================================================
#  RageCoop Remake - share package builder
#  dist\RageCoopRemake + README + LICENSE -> dist\RageCoop-Remake-Share-<version>.zip
#  Usage: powershell -ExecutionPolicy Bypass -File paylas.ps1
#  (Run build.ps1 first.)
# =============================================================================
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dist = Join-Path $root 'dist\RageCoopRemake'
$csproj = Join-Path $root 'src\RageCoop.Launcher\RageCoop.Launcher.csproj'
$version = ([xml](Get-Content $csproj -Raw)).Project.PropertyGroup |
    ForEach-Object { $_.Version } |
    Where-Object { $_ } |
    Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($version)) { $version = 'dev' }
$version = ([string]$version).Trim()
$zip = Join-Path $root "dist\RageCoop-Remake-Share-$version.zip"
$latestZip = Join-Path $root 'dist\RageCoop-Remake-Share.zip'
$stage = Join-Path $env:TEMP ('ragecoop-share-' + [Guid]::NewGuid().ToString('N'))

Write-Host "== RageCoop Remake Share Package ($version) ==" -ForegroundColor Cyan

if (-not (Test-Path (Join-Path $dist 'RageCoop.Launcher.exe'))) {
    Write-Host "ERROR: dist not found. Run build.ps1 first." -ForegroundColor Red
    exit 1
}
if (-not (Test-Path (Join-Path $root 'README.tr.md')) -or -not (Test-Path (Join-Path $root 'README.md'))) {
    Write-Host "ERROR: README.tr.md / README.md not found." -ForegroundColor Red
    exit 1
}

New-Item -ItemType Directory -Force -Path (Join-Path $stage 'RageCoop-Remake') | Out-Null
Copy-Item (Join-Path $dist '*') (Join-Path $stage 'RageCoop-Remake') -Recurse -Force
Copy-Item (Join-Path $root 'README.tr.md') (Join-Path $stage 'RageCoop-Remake\README.tr.md') -Force
Copy-Item (Join-Path $root 'README.md') (Join-Path $stage 'RageCoop-Remake\README.md') -Force
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') (Join-Path $stage 'RageCoop-Remake\THIRD-PARTY-NOTICES.md') -Force
Copy-Item (Join-Path $root 'LICENSE.md') (Join-Path $stage 'RageCoop-Remake\LICENSE.md') -Force

if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $stage 'RageCoop-Remake') -DestinationPath $zip -CompressionLevel Optimal
try { Remove-Item $stage -Recurse -Force } catch { }
Copy-Item $zip $latestZip -Force

Write-Host ""
Write-Host "Share package created:" -ForegroundColor Green
Write-Host "  $zip"
Write-Host "  $latestZip  (latest copy)"

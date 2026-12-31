# RageCoop Remake v3 - build script
# Usage: powershell -ExecutionPolicy Bypass -File build.ps1
# Output: dist\RageCoopRemake\RageCoop.Launcher.exe
$ErrorActionPreference = "Stop"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"

$root = $PSScriptRoot
$dist = Join-Path $root "dist\RageCoopRemake"
$vendor = Join-Path $root "vendor\Distribution"

Write-Host "== RageCoop Remake v3 build ==" -ForegroundColor Cyan
Write-Host "Root:   $root"
Write-Host "Output: $dist"
Write-Host ""

if (Test-Path $dist) {
    Write-Host "[1/9] Cleaning old output..."
    Remove-Item $dist -Recurse -Force
} else {
    Write-Host "[1/9] Clean not needed."
}
New-Item -ItemType Directory -Force $dist | Out-Null

Write-Host "[2/9] Building game companion script (RageCoop.Remake.Client)..."
$companionProj = Join-Path $root "src\RageCoop.Companion\RageCoop.Companion.csproj"
dotnet build $companionProj -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "Companion script build failed." }
$companionDll = Join-Path $root "src\RageCoop.Companion\bin\Release\net48\RageCoop.Remake.Client.dll"
if (-not (Test-Path $companionDll)) { throw "Companion DLL not found: $companionDll" }
$vendorScripts = Join-Path $vendor "Client\Scripts"
New-Item -ItemType Directory -Force $vendorScripts | Out-Null
Copy-Item $companionDll (Join-Path $vendorScripts "RageCoop.Remake.Client.dll") -Force

Write-Host "[3/9] Publishing launcher (WinForms shell)..."
dotnet publish (Join-Path $root "src\RageCoop.Launcher\RageCoop.Launcher.csproj") `
    -c Release -o $dist --nologo
if ($LASTEXITCODE -ne 0) { throw "Launcher publish failed." }

Write-Host "[4/9] Publishing sync server..."
$syncOut = Join-Path $dist "Distribution\SyncServer"
dotnet publish (Join-Path $root "src\RageCoop.SyncServer\RageCoop.SyncServer.csproj") `
    -c Release -o $syncOut --nologo
if ($LASTEXITCODE -ne 0) { throw "SyncServer publish failed." }

Write-Host "[5/9] Copying the RageCoop distribution (client, SHVDN, server, components)..."
if (-not (Test-Path (Join-Path $vendor "Server\RageCoop.Server.exe"))) {
    throw "RageCoop server files not found in vendor\Distribution\Server."
}
if (-not (Test-Path (Join-Path $vendor "Client\Scripts\RageCoop\RageCoop.Client.dll"))) {
    throw "RageCoop client files not found in vendor\Distribution\Client."
}
robocopy $vendor (Join-Path $dist "Distribution") /E /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "robocopy distribution failed ($LASTEXITCODE)." }
Copy-Item (Join-Path $root "LICENSE.md") (Join-Path $dist "Distribution\LICENSE.md") -Force

Write-Host "[6/9] Publishing SyncTool..."
$toolOut = Join-Path $dist "tools\SyncTool"
dotnet publish (Join-Path $root "src\RageCoop.SyncTool\RageCoop.SyncTool.csproj") `
    -c Release -o $toolOut --nologo
if ($LASTEXITCODE -ne 0) { throw "SyncTool publish failed." }

Write-Host "[7/9] Publishing ServerMode host (VDS)..."
$hostOut = Join-Path $dist "tools\ServerHost"
dotnet publish (Join-Path $root "src\RageCoop.ServerHost\RageCoop.ServerHost.csproj") `
    -c Release -o $hostOut --nologo
if ($LASTEXITCODE -ne 0) { throw "ServerHost publish failed." }

Write-Host "[8/9] Building standalone AddonPed+ mod..."
$pedScriptDll = Join-Path $root "src\RageCoop.PedSelector\bin\Release\net48\AddonPedPlus.dll"
dotnet build (Join-Path $root "src\RageCoop.PedSelector\RageCoop.PedSelector.csproj") -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "Ped selector script build failed." }
if (-not (Test-Path $pedScriptDll)) { throw "Ped selector script DLL not found: $pedScriptDll" }
$pedOut = Join-Path $dist "AddonPedPlus"
dotnet publish (Join-Path $root "src\RageCoop.PedSelector.App\RageCoop.PedSelector.App.csproj") -c Release -o $pedOut --nologo
if ($LASTEXITCODE -ne 0) { throw "Ped selector app publish failed." }
$pedPayload = Join-Path $pedOut "payload"
New-Item -ItemType Directory -Force $pedPayload | Out-Null
Copy-Item $pedScriptDll (Join-Path $pedPayload "AddonPedPlus.dll") -Force

Write-Host "[9/9] Cleaning stray publish files..."
# Launcher is published as a single file; keep the root clean.
Remove-Item (Join-Path $dist "*.pdb") -ErrorAction SilentlyContinue
Remove-Item (Join-Path $dist "RageCoop.SyncServer.exe") -ErrorAction SilentlyContinue
Remove-Item (Join-Path $dist "RageCoop.SyncServer.deps.json") -ErrorAction SilentlyContinue
Remove-Item (Join-Path $dist "RageCoop.SyncServer.runtimeconfig.json") -ErrorAction SilentlyContinue

Write-Host ""
Write-Host "Build complete." -ForegroundColor Green
Write-Host "Run: $dist\RageCoop.Launcher.exe"

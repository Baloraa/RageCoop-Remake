$ErrorActionPreference = 'Stop'

$toolsDir = Split-Path -Parent $MyInvocation.MyCommand.Definition

$packageArgs = @{
  packageName   = 'ragecoop-remake'
  fileFullPath  = Join-Path $toolsDir 'RageCoop.Launcher.exe'
  checksum      = '080cb8e1839e3bcea7c7836c1df862cab8d112af0b6f8bc86e8d0b5088abcc2a'
  checksumType  = 'sha256'
}

# Launcher taşınabilir bir exe'dir; kurulum yalnızca araç dizinine yerleştirir.
$installDir = Join-Path (Get-ToolsLocation) 'RageCoopRemake'
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item $packageArgs.fileFullPath (Join-Path $installDir 'RageCoop.Launcher.exe') -Force

Write-Host "RageCoop Remake $installDir klasörüne kuruldu."

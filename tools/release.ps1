param(
    [string]$Version = "3.2.0",
    [string]$Repo = "Baloraa/RageCoop-Remake",
    [string]$NotesFile = ""
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$dist = Join-Path $root 'dist\RageCoopRemake'

# Token: GITHUB_TOKEN env var first, else the git credential store. Never printed.
$token = $env:GITHUB_TOKEN
if ([string]::IsNullOrWhiteSpace($token)) {
    $cred = "protocol=https`nhost=github.com`n`n" | git credential fill
    $token = ($cred | Select-String '^password=').ToString().Substring(9).Trim()
}
if ([string]::IsNullOrWhiteSpace($token)) { throw 'GitHub token not found.' }
$headers = @{ Authorization = "token $token"; 'User-Agent' = 'RageCoop-Release'; Accept = 'application/vnd.github+json' }

# English release notes: NotesFile, or the matching section from CHANGELOG.md.
$notes = ""
if (-not [string]::IsNullOrWhiteSpace($NotesFile) -and (Test-Path $NotesFile)) {
    $notes = (Get-Content $NotesFile -Raw -Encoding UTF8).Trim()
} else {
    $changelog = Join-Path $root 'CHANGELOG.md'
    if (Test-Path $changelog) {
        $collect = $false
        $lines = New-Object System.Collections.Generic.List[string]
        foreach ($line in (Get-Content $changelog -Encoding UTF8)) {
            if ($line -match '^##\s+') {
                if ($line -match ('^##\s+' + [regex]::Escape($Version) + '(\s|$|—|-|:)')) {
                    $collect = $true
                    $lines.Add("## RageCoop Remake $Version")
                    continue
                }
                elseif ($collect) { break }
            }
            if ($collect) { $lines.Add($line) }
        }
        $notes = ($lines -join "`n").Trim()
    }
}
if ([string]::IsNullOrWhiteSpace($notes)) {
    $notes = "## RageCoop Remake $Version`n`nSee CHANGELOG.md for details."
}

$json = @{ tag_name = "v$Version"; name = "RageCoop Remake $Version"; body = $notes; draft = $false; prerelease = $false } | ConvertTo-Json -Depth 5
# Send real UTF-8 bytes so non-ASCII characters in notes stay valid JSON.
$body = [System.Text.Encoding]::UTF8.GetBytes($json)
$api = "https://api.github.com/repos/$Repo/releases"

$existing = Invoke-RestMethod -Uri $api -Headers $headers -Method Get |
    Where-Object { $_.tag_name -eq "v$Version" } | Select-Object -First 1

if ($existing) {
    Write-Host "Release already exists: $($existing.html_url)"
    $release = $existing
} else {
    $release = Invoke-RestMethod -Uri $api -Headers $headers -Method Post -Body $body -ContentType 'application/json; charset=utf-8'
    Write-Host "Release created: $($release.html_url)"
}

# Upload every release file (portable package, launcher exe, game helper script).
$assets = @(
    @{ Path = Join-Path $root "dist\RageCoop-Remake-Share-$Version.zip"; Name = "RageCoop-Remake-Share-$Version.zip"; Type = 'application/zip' },
    @{ Path = Join-Path $dist 'RageCoop.Launcher.exe'; Name = 'RageCoop.Launcher.exe'; Type = 'application/octet-stream' },
    @{ Path = Join-Path $dist 'Distribution\Client\Scripts\RageCoop.Remake.Client.dll'; Name = 'RageCoop.Remake.Client.dll'; Type = 'application/octet-stream' }
)

$currentAssets = Invoke-RestMethod -Uri "$api/$($release.id)/assets" -Headers $headers -Method Get
foreach ($a in $assets) {
    $name = $a.Name
    if (-not (Test-Path $a.Path)) { Write-Host "SKIPPED (missing): $($a.Path)"; continue }
    $old = $currentAssets | Where-Object { $_.name -eq $name } | Select-Object -First 1
    if ($old) {
        try {
            Invoke-RestMethod -Uri $old.url -Headers $headers -Method Delete | Out-Null
            Write-Host "Removed old asset: $name"
        } catch {
            Write-Host "Could not remove old asset ($name): $($_.Exception.Message)"
        }
    }
    $upload = "https://uploads.github.com/repos/$Repo/releases/$($release.id)/assets?name=$name"
    $bytes = [System.IO.File]::ReadAllBytes($a.Path)
    try {
        $res = Invoke-RestMethod -Uri $upload -Headers $headers -Method Post -Body $bytes -ContentType $a.Type
        Write-Host "Uploaded: $($res.name) ($([math]::Round($res.size/1MB,2)) MB)"
    } catch {
        Write-Host "ERROR ($name): $($_.Exception.Message)"
    }
}

Write-Host "DONE: $($release.html_url)"

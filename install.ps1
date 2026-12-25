<#
.SYNOPSIS
    Install or uninstall awaex from a GitHub Release Inno Setup installer.
.EXAMPLE
    irm https://raw.githubusercontent.com/WWW4R4E/awaex/main/install.ps1 | iex
.EXAMPLE
    & ([scriptblock]::Create((irm https://raw.githubusercontent.com/WWW4R4E/awaex/main/install.ps1))) -Uninstall
#>
[CmdletBinding()]
param(
    [string]$Tag,
    [string]$Repo = 'WWW4R4E/awaex',
    [switch]$Interactive,
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

if ($Uninstall) {
    $installDir = (Get-ItemProperty -Path 'HKCU:\Software\awaex' -Name InstallDir -ErrorAction SilentlyContinue).InstallDir
    if (-not $installDir) { $installDir = Join-Path $env:LOCALAPPDATA 'Programs\awaex' }
    $uninstaller = Join-Path $installDir 'unins000.exe'
    if (Test-Path -LiteralPath $uninstaller) {
        Start-Process -FilePath $uninstaller -ArgumentList '/VERYSILENT','/NORESTART' -Wait
    } else {
        Remove-Item -LiteralPath $installDir -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\awaex') -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -LiteralPath (Join-Path $env:USERPROFILE 'Desktop\awaex.lnk') -Force -ErrorAction SilentlyContinue
        Remove-Item -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\com.awaex.client.setup_is1' -Recurse -Force -ErrorAction SilentlyContinue
    }
    Write-Host 'awaex uninstalled.'
    return
}

$headers = @{
    'User-Agent' = 'awaex-installer'
    'Accept'     = 'application/vnd.github+json'
}
$api = if ($Tag) {
    "https://api.github.com/repos/$Repo/releases/tags/$Tag"
} else {
    "https://api.github.com/repos/$Repo/releases/latest"
}

Write-Host "Querying GitHub release: $api"
$release = Invoke-RestMethod -Uri $api -Headers $headers
$tag = if ($Tag) { $Tag } else { $release.tag_name }
$ver = ($tag -replace '^v', '')
$assetName = "awaex-$ver-win-x64-Setup.exe"
$asset = $release.assets | Where-Object { $_.name -eq $assetName } | Select-Object -First 1
if (-not $asset) {
    throw "Release $tag does not contain $assetName"
}

$tmp = Join-Path $env:TEMP ("awaex-install-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp -Force | Out-Null
$setup = Join-Path $tmp $assetName
$sums = Join-Path $tmp 'SHA256SUMS.txt'

try {
    Write-Host "Downloading $assetName ..."
    Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $setup -Headers $headers

    $sumsAsset = $release.assets | Where-Object { $_.name -eq 'SHA256SUMS.txt' } | Select-Object -First 1
    if ($sumsAsset) {
        try {
            Invoke-WebRequest -Uri $sumsAsset.browser_download_url -OutFile $sums -Headers $headers
            $expected = (Get-Content $sums | Where-Object { $_ -match '\s+' + [regex]::Escape($assetName) + '$' } |
                Select-Object -First 1) -split '\s+' | Select-Object -First 1
            $actual = (Get-FileHash -Path $setup -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($expected -and $expected.ToLowerInvariant() -ne $actual) {
                throw "SHA256 mismatch for $assetName (expected $expected, got $actual)"
            }
            Write-Host 'SHA256 verified.'
        } catch {
            Write-Warning "Checksum verification skipped: $($_.Exception.Message)"
        }
    }

    $argsList = if ($Interactive) { @() } else { @('/VERYSILENT', '/NORESTART') }
    Write-Host "Running $assetName ..."
    $proc = Start-Process -FilePath $setup -ArgumentList $argsList -Wait -PassThru
    if ($proc.ExitCode -ne 0) {
        throw "Installer exited with code $($proc.ExitCode)"
    }
    Write-Host "awaex $tag installed to $env:LOCALAPPDATA\Programs\awaex"
} finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}

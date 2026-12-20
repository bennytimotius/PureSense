param(
    [switch]$InstallDotNet,
    [switch]$InstallUsbip,
    [switch]$InstallHidHide,
    [string]$RebootFlagPath = ""
)

$ErrorActionPreference = "Continue"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$installedDriver = $false

function Test-WingetAvailable {
    return [bool](Get-Command winget.exe -ErrorAction SilentlyContinue)
}

function Install-ViaWinget {
    param([string]$PackageId, [string]$DisplayName, [switch]$Silent)
    if (-not (Test-WingetAvailable)) { return $false }
    Write-Host "`nInstalling $DisplayName via winget..." -ForegroundColor Cyan
    $args = @("install", "--id", $PackageId, "--exact", "--source", "winget", "--accept-package-agreements", "--accept-source-agreements")
    if ($Silent) { $args += "--silent" }
    & winget.exe @args
    $code = $LASTEXITCODE
    if ($code -eq 0 -or $code -eq -1978335189) {
        Write-Host "$DisplayName installed successfully." -ForegroundColor Green
        return $true
    }
    Write-Host "winget exited with code $code; trying direct download..." -ForegroundColor Yellow
    return $false
}

function Install-DotNet8Direct {
    $url = "https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe"
    $outFile = Join-Path $env:TEMP "windowsdesktop-runtime-8-win-x64.exe"
    try {
        Write-Host "`nDownloading .NET 8 Desktop Runtime (x64) from Microsoft..." -ForegroundColor Cyan
        Invoke-WebRequest -Uri $url -OutFile $outFile -UseBasicParsing
        Write-Host "Installing .NET 8 Desktop Runtime..." -ForegroundColor Cyan
        $p = Start-Process -FilePath $outFile -ArgumentList "/install", "/quiet", "/norestart" -Wait -PassThru
        Remove-Item -LiteralPath $outFile -Force -ErrorAction SilentlyContinue
        if ($p.ExitCode -eq 0 -or $p.ExitCode -eq 3010) {
            Write-Host ".NET 8 Desktop Runtime installed successfully." -ForegroundColor Green
            return $true
        }
        Write-Host ".NET 8 installer exited with code $($p.ExitCode)." -ForegroundColor Yellow
        return $false
    } catch {
        Write-Host "Could not auto-download .NET 8 Desktop Runtime: $_" -ForegroundColor Red
        Start-Process "https://dotnet.microsoft.com/download/dotnet/8.0"
        return $false
    }
}

function Install-ViaGitHubRelease {
    param([string]$Repo, [string]$DisplayName, [string]$AssetRegex, [string]$ReleasesUrl)
    try {
        Write-Host "`nDownloading latest $DisplayName from GitHub..." -ForegroundColor Cyan
        $headers = @{ "User-Agent" = "PureSense-Setup" }
        $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/releases/latest" -Headers $headers -TimeoutSec 20
        $asset = $release.assets | Where-Object { $_.name -match $AssetRegex } | Select-Object -First 1
        if (-not $asset) {
            throw "No matching installer asset found in latest release."
        }
        $outFile = Join-Path $env:TEMP $asset.name
        Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $outFile -Headers $headers -UseBasicParsing
        Write-Host "Launching $($asset.name)..." -ForegroundColor Cyan
        if ($outFile -match '\.msi$') {
            $p = Start-Process msiexec.exe -ArgumentList "/i `"$outFile`"" -Wait -PassThru
        } else {
            $p = Start-Process $outFile -Wait -PassThru
        }
        Remove-Item $outFile -Force -ErrorAction SilentlyContinue
        if ($p.ExitCode -eq 0 -or $p.ExitCode -eq 3010) {
            Write-Host "$DisplayName setup finished." -ForegroundColor Green
            return $true
        }
        Write-Host "$DisplayName installer exited with code $($p.ExitCode)." -ForegroundColor Yellow
        return $false
    } catch {
        Write-Host "Could not auto-download $DisplayName : $_" -ForegroundColor Red
        Write-Host "Opening official download page: $ReleasesUrl" -ForegroundColor Yellow
        Start-Process $ReleasesUrl
        return $false
    }
}

Write-Host "========================================" -ForegroundColor Cyan
Write-Host "  PureSense Runtime & Driver Setup" -ForegroundColor Cyan
Write-Host "========================================" -ForegroundColor Cyan

if ($InstallDotNet) {
    $ok = Install-ViaWinget -PackageId "Microsoft.DotNet.DesktopRuntime.8" -DisplayName ".NET 8 Desktop Runtime" -Silent
    if (-not $ok) {
        $null = Install-DotNet8Direct
    }
}

if ($InstallUsbip) {
    $ok = Install-ViaWinget -PackageId "vadimgrn.usbip-win2" -DisplayName "usbip-win2"
    if (-not $ok) {
        $ok = Install-ViaGitHubRelease -Repo "vadimgrn/usbip-win2" -DisplayName "usbip-win2" -AssetRegex '(?i)(x64.*|usbip.*)\.(exe|msi)$' -ReleasesUrl "https://github.com/vadimgrn/usbip-win2/releases/latest"
    }
    if ($ok) { $installedDriver = $true }
}

if ($InstallHidHide) {
    $ok = Install-ViaWinget -PackageId "Nefarius.HidHide" -DisplayName "HidHide"
    if (-not $ok) {
        $ok = Install-ViaGitHubRelease -Repo "nefarius/HidHide" -DisplayName "HidHide" -AssetRegex '(?i)HidHide.*\.(exe|msi)$' -ReleasesUrl "https://github.com/nefarius/HidHide/releases/latest"
    }
    if ($ok) { $installedDriver = $true }
}

if ($installedDriver -and $RebootFlagPath) {
    Set-Content -Path $RebootFlagPath -Value "1" -Encoding ASCII
    Write-Host "`nDriver installation complete. A Windows restart is recommended." -ForegroundColor Green
} else {
    Write-Host "`nDone." -ForegroundColor Cyan
}
Start-Sleep -Seconds 2

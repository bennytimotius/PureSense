param(
    [Parameter(Mandatory = $true)]
    [string]$Version,
    [string]$Message = "",
    [switch]$SkipLocalInstall
)

$ErrorActionPreference = "Stop"

function Write-Utf8NoBom([string]$Path, [string]$Text) {
    $enc = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($Path, $Text, $enc)
}

function Run-Tool([string]$Label, [scriptblock]$Command) {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    try {
        & $Command
        if ($LASTEXITCODE -ne 0) {
            throw "$Label failed (exit code $LASTEXITCODE)."
        }
    } finally {
        $ErrorActionPreference = $prev
    }
}

try {
    if ($Version -notmatch '^\d+\.\d+\.\d+$') {
        throw "Version must look like 1.1.0 (got '$Version')."
    }

    $root = Split-Path -Parent $MyInvocation.MyCommand.Path
    $repoUrl = "https://github.com/bennytimotius/PureSense.git"
    $version4 = "$Version.0"
    if ([string]::IsNullOrWhiteSpace($Message)) {
        $Message = "Release v$Version"
    }

    Set-Location $root

    # 1. Verify required tools
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw "dotnet SDK not found in PATH." }
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) { throw "git not found in PATH." }

    $iscc = $null
    $isccCandidates = @(
        (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    )
    foreach ($c in $isccCandidates) {
        if ($c -and (Test-Path $c)) { $iscc = $c; break }
    }
    if (-not $iscc) { throw "Inno Setup 6 (ISCC.exe) not found." }

    # 2. Ensure .gitignore protects against build/backup junk
    $gitignorePath = Join-Path $root ".gitignore"
    $requiredIgnores = @(
        "bin/",
        "obj/",
        "publish/",
        "dist/",
        ".vs/",
        "*.user",
        "*.bak",
        "*.orig",
        "*.log",
        "*.pdb",
        "puresense-settings.json",
        "drivers-reboot.flag"
    )
    if (-not (Test-Path $gitignorePath)) {
        Write-Utf8NoBom $gitignorePath (($requiredIgnores -join "`r`n") + "`r`n")
    } else {
        $giLines = [System.IO.File]::ReadAllLines($gitignorePath)
        $missing = $requiredIgnores | Where-Object { $giLines -notcontains $_ }
        if ($missing.Count -gt 0) {
            $updated = ($giLines + "" + $missing) -join "`r`n"
            Write-Utf8NoBom $gitignorePath ($updated + "`r`n")
        }
    }

    # 3. Sync version across source code & installer script
    $csproj = Join-Path $root "src\Kopru.PureTray\PureSense.csproj"
    if (Test-Path $csproj) {
        $xml = [System.IO.File]::ReadAllText($csproj)
        foreach ($tag in @(
            @{ Name = "Version"; Val = $Version },
            @{ Name = "AssemblyVersion"; Val = $version4 },
            @{ Name = "FileVersion"; Val = $version4 },
            @{ Name = "InformationalVersion"; Val = $Version }
        )) {
            $pattern = "<$($tag.Name)>[^<]*</$($tag.Name)>"
            $replacement = "<$($tag.Name)>$($tag.Val)</$($tag.Name)>"
            if ($xml -match $pattern) {
                $xml = [regex]::Replace($xml, $pattern, $replacement)
            } else {
                $xml = [regex]::Replace($xml, "(<PropertyGroup[^>]*>)", "`$1`r`n    $replacement", 1)
            }
        }
        Write-Utf8NoBom $csproj $xml
    } else {
        throw "Could not find $csproj"
    }

    $programCs = Join-Path $root "src\Kopru.PureTray\Program.cs"
    if (Test-Path $programCs) {
        $cs = [System.IO.File]::ReadAllText($programCs)
        if ($cs -match 'AppVersion\s*=\s*"[^"]*"') {
            $cs = [regex]::Replace($cs, 'AppVersion\s*=\s*"[^"]*"', "AppVersion = `"$Version`"")
            Write-Utf8NoBom $programCs $cs
        } else {
            Write-Host "Warning: AppVersion constant not found in Program.cs (skipped)." -ForegroundColor Yellow
        }
    }

    $issPath = Join-Path $root "installer\PureSense.iss"
    if (Test-Path $issPath) {
        $iss = [System.IO.File]::ReadAllText($issPath)
        $iss = [regex]::Replace($iss, '(?m)^AppVersion=.*$', "AppVersion=$Version")
        $iss = [regex]::Replace($iss, '(?m)^VersionInfoVersion=.*$', "VersionInfoVersion=$version4")
        $iss = [regex]::Replace($iss, '(?m)^OutputBaseFilename=.*$', "OutputBaseFilename=PureSense-Setup-$Version")
        Write-Utf8NoBom $issPath $iss
    $readmePath = Join-Path $root "README.md"
    if (Test-Path $readmePath) {
        $rm = [System.IO.File]::ReadAllText($readmePath)
        $rm = [regex]::Replace($rm, 'PureSense-Setup-\d+\.\d+\.\d+\.exe', "PureSense-Setup-$Version.exe")
        $rm = [regex]::Replace($rm, 'Download Installer \(v\d+\.\d+\.\d+\)', "Download Installer (v$Version)")
        Write-Utf8NoBom $readmePath $rm
    }
    } else {
        throw "Could not find $issPath"
    }

    # 4. Clean publish and rebuild app + installer
    $publishDir = Join-Path $root "publish\PureSense"
    if (Test-Path $publishDir) {
        Remove-Item $publishDir -Recurse -Force
    }

    Write-Host "`n[1/4] Publishing PureSense v$Version..." -ForegroundColor Cyan
    Run-Tool "dotnet publish" {
        dotnet publish $csproj -c Release -r win-x64 --self-contained false `
            -p:PublishSingleFile=true `
            -p:DebugType=none -p:DebugSymbols=false `
            -o $publishDir
    }

    Write-Host "`n[2/4] Compiling installer PureSense-Setup-$Version.exe..." -ForegroundColor Cyan
    Run-Tool "ISCC" {
        & $iscc $issPath
    }

    $setupExe = Join-Path $root "dist\PureSense-Setup-$Version.exe"
    if (-not (Test-Path $setupExe)) {
        throw "Expected installer not found at $setupExe"
    }

    # 4b. Auto-updating installed PureSense so you can test right away
    if (-not $SkipLocalInstall) {
    Write-Host "`nUpdating & restarting local installed PureSense..." -ForegroundColor Cyan
    $prev = $ErrorActionPreference; $ErrorActionPreference = "Continue"
    taskkill.exe /F /T /IM PureSense.exe 2>$null | Out-Null
    $ErrorActionPreference = $prev
    for ($w = 0; $w -lt 15; $w++) {
        if (-not (Get-Process -Name "PureSense" -ErrorAction SilentlyContinue)) { break }
        Start-Sleep -Milliseconds 500
    }
    Start-Sleep -Seconds 1
    $installDir = "$env:LOCALAPPDATA\Programs\PureSense"
    if (-not (Test-Path $installDir)) { New-Item -ItemType Directory -Path $installDir | Out-Null }
    $copied = $false
    for ($try = 1; $try -le 5; $try++) {
        try {
            Copy-Item (Join-Path $publishDir "*") -Destination $installDir -Recurse -Force
            $copied = $true
            break
        } catch {
            if ($try -eq 5) { throw }
            Start-Sleep -Seconds 1
        }
    }
    Start-Process -FilePath (Join-Path $installDir "PureSense.exe")
    } else {
        Write-Host "
Skipped local app update (-SkipLocalInstall)." -ForegroundColor Yellow
    }
    # 5. Link local folder to GitHub on first run (keeps all local files intact)
    Write-Host "`n[3/4] Syncing source code with GitHub..." -ForegroundColor Cyan
    $branch = "main"
    if (-not (Test-Path (Join-Path $root ".git"))) {
        Write-Host "First-time setup: linking folder to $repoUrl..." -ForegroundColor Yellow
        Run-Tool "git init" { git init }
        Run-Tool "git remote add" { git remote add origin $repoUrl }
        Run-Tool "git fetch" { git fetch origin }

        $prev = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        git rev-parse --verify origin/main 2>$null | Out-Null
        if ($LASTEXITCODE -ne 0) { $branch = "master" }
        $ErrorActionPreference = $prev

        Run-Tool "git branch" { git checkout -B $branch }
        Run-Tool "git reset" { git reset --mixed "origin/$branch" }

        $deleted = @(git diff --name-only --diff-filter=D)
        if ($deleted.Count -gt 0) {
            Write-Host "`nThese files exist on GitHub but are missing locally:" -ForegroundColor Yellow
            $deleted | ForEach-Object { Write-Host "  - $_" }
            $restoreAns = Read-Host "Restore them from GitHub so they are not deleted? (Y/n)"
            if ($restoreAns -notmatch '^[Nn]') {
                foreach ($f in $deleted) {
                    Run-Tool "git restore $f" { git checkout "origin/$branch" -- $f }
                }
            }
        }
    } else {
        $prev = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        $curBranch = (git branch --show-current).Trim()
        $ErrorActionPreference = $prev
        if ($curBranch) { $branch = $curBranch }
    }

    # Ensure git user identity is set
    $prev = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    $gName = (git config user.name)
    $gEmail = (git config user.email)
    $ErrorActionPreference = $prev
    if ([string]::IsNullOrWhiteSpace($gName)) {
        $gName = Read-Host "Enter git commit name (e.g. bennytimotius)"
        Run-Tool "git config user.name" { git config user.name $gName }
    }
    if ([string]::IsNullOrWhiteSpace($gEmail)) {
        $gEmail = Read-Host "Enter git commit email"
        Run-Tool "git config user.email" { git config user.email $gEmail }
    }

    # Review changes before committing & pushing
    Run-Tool "git add" { git add -A }
    Write-Host "`nFiles to commit:" -ForegroundColor Cyan
    git status --short

    $proceed = Read-Host "`nCommit and push source + tag v$Version to GitHub? (y/N)"
    if ($proceed -notmatch '^[Yy]') {
        Write-Host "Build complete! Git push skipped." -ForegroundColor Yellow
        Write-Host "Installer ready at: $setupExe"
        return
    }

    $prev = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    git diff --cached --quiet
    $hasChanges = ($LASTEXITCODE -ne 0)
    $ErrorActionPreference = $prev

    if ($hasChanges) {
        Run-Tool "git commit" { git commit -m $Message }
    } else {
        Write-Host "No source code changes to commit." -ForegroundColor Yellow
    }

    # Push branch and tag
    Run-Tool "git push branch" { git push -u origin $branch }

    $tagName = "v$Version"
    $prev = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    git rev-parse --verify "refs/tags/$tagName" 2>$null | Out-Null
    $tagExists = ($LASTEXITCODE -eq 0)
    $ErrorActionPreference = $prev

    if ($tagExists) {
        $moveTag = Read-Host "Tag $tagName already exists. Move it to this commit? (y/N)"
        if ($moveTag -match '^[Yy]') {
            Run-Tool "git tag -f" { git tag -f $tagName }
            Run-Tool "git push tag" { git push origin $tagName --force }
        }
    } else {
        Run-Tool "git tag" { git tag $tagName }
        Run-Tool "git push tag" { git push origin $tagName }
    }

    # 6. Upload installer to GitHub Release if GitHub CLI (gh) is logged in
    Write-Host "`n[4/4] GitHub Release asset..." -ForegroundColor Cyan
    $ghReady = $false
    if (Get-Command gh -ErrorAction SilentlyContinue) {
        $prev = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        gh auth status 2>$null | Out-Null
        $ghReady = ($LASTEXITCODE -eq 0)
        $ErrorActionPreference = $prev
    }

    if ($ghReady) {
        $prev = $ErrorActionPreference
        $ErrorActionPreference = "Continue"
        gh release view $tagName 2>$null | Out-Null
        $relExists = ($LASTEXITCODE -eq 0)
        $ErrorActionPreference = $prev

        if ($relExists) {
            Run-Tool "gh release upload" { gh release upload $tagName $setupExe --clobber }
        } else {
            Run-Tool "gh release create" { gh release create $tagName $setupExe --title "PureSense $tagName" --notes $Message }
        }
        Write-Host "Release $tagName updated automatically!" -ForegroundColor Green
    } else {
        Write-Host "Source code and tag $tagName pushed!" -ForegroundColor Green
        Write-Host "Upload this file manually to GitHub Release ${tagName}:" -ForegroundColor Yellow
        Write-Host "  $setupExe"
        Write-Host "  https://github.com/bennytimotius/PureSense/releases"
    }
} catch {
    Write-Host "`nERROR: $($_.Exception.Message)" -ForegroundColor Red
}
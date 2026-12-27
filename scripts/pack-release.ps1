param(
    [string]$Version = "2.0.0",
    [string]$Rid = "win-x64"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

# Normalize version if a leading 'v' is passed (e.g., v2.0.0 -> 2.0.0)
$CleanVersion = $Version.TrimStart('v', 'V')
if ([string]::IsNullOrWhiteSpace($CleanVersion)) {
    throw "Version cannot be empty."
}

$RepoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $RepoRoot
try {
    $DotnetExe = if (Get-Command dotnet -ErrorAction SilentlyContinue) {
        "dotnet"
    } elseif (Test-Path "C:\Program Files\dotnet\dotnet.exe") {
        "C:\Program Files\dotnet\dotnet.exe"
    } else {
        throw "Could not find dotnet SDK executable."
    }

    $VpkExe = Join-Path $env:USERPROFILE ".dotnet\tools\vpk.exe"
    if (-not (Test-Path $VpkExe)) {
        $VpkCmd = Get-Command vpk -ErrorAction SilentlyContinue
        if ($null -ne $VpkCmd) {
            $VpkExe = $VpkCmd.Source
        } else {
            throw "Velopack CLI (vpk.exe) not found at '$VpkExe'. Install it with: dotnet tool install -g vpk"
        }
    }

    $AppProj = Join-Path $RepoRoot "src\MoneyOverlay.App\MoneyOverlay.App.csproj"
    $IconPath = Join-Path $RepoRoot "src\MoneyOverlay.App\Assets\app.ico"
    $PublishDir = Join-Path $RepoRoot "publish"
    $ReleasesDir = Join-Path $RepoRoot "Releases"

    Write-Host "==> Running tests (Release)..." -ForegroundColor Cyan
    & $DotnetExe test "MoneyOverlay.sln" -c Release
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet test failed with exit code $LASTEXITCODE."
    }

    if (Test-Path $PublishDir) {
        Write-Host "==> Cleaning publish directory..." -ForegroundColor Cyan
        Remove-Item -Path $PublishDir -Recurse -Force
    }

    Write-Host "==> Publishing MoneyOverlay v$CleanVersion ($Rid, self-contained)..." -ForegroundColor Cyan
    & $DotnetExe publish $AppProj -c Release -r $Rid --self-contained -p:Version=$CleanVersion -o $PublishDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }

    if (-not (Test-Path $ReleasesDir)) {
        New-Item -ItemType Directory -Path $ReleasesDir -Force | Out-Null
    }

    Write-Host "==> Packing Velopack release v$CleanVersion..." -ForegroundColor Cyan
    & $VpkExe pack `
        --packId MoneyOverlay `
        --packTitle "Money Overlay" `
        --packVersion $CleanVersion `
        --runtime $Rid `
        --packDir $PublishDir `
        --mainExe MoneyOverlay.exe `
        --icon $IconPath `
        --outputDir $ReleasesDir
    if ($LASTEXITCODE -ne 0) {
        throw "vpk pack failed with exit code $LASTEXITCODE."
    }

    Write-Host "==> Release artifacts generated in: $ReleasesDir" -ForegroundColor Green
    Get-ChildItem -Path $ReleasesDir -File | Sort-Object Name | Format-Table Name, Length, LastWriteTime -AutoSize
}
finally {
    Pop-Location
}

$ErrorActionPreference = "Stop"

# ============================================================================
# VELOPACK INSTALLER BUILD SCRIPT
# ============================================================================

# Configuration
$configuration = "Release"
$frameworkWin = "net9.0-windows10.0.19041.0"
$appName = "Voizy Go Test"
$appId = "com.voizy.go.test"
$exeName = "Voizy-Go-Test-Setup.exe"

# Get project directory and name
$projectDir = Split-Path $MyInvocation.MyCommand.Path
Set-Location $projectDir

$csproj = Get-ChildItem -Path $projectDir -Filter *.csproj | Select-Object -First 1
if (-not $csproj) {
    Write-Error "No .csproj file found in $projectDir"
}

$projectName = [System.IO.Path]::GetFileNameWithoutExtension($csproj.Name)
$publishRoot = Join-Path $projectDir "publish"

Write-Host "Building $projectName for Windows..."
Write-Host "Configuration: $configuration"
Write-Host "Framework: $frameworkWin"
Write-Host ""

# Create publish directory if it doesn't exist
if (-not (Test-Path $publishRoot)) {
    Write-Host "Creating publish directory: $publishRoot"
    New-Item -ItemType Directory -Path $publishRoot | Out-Null
}

# Clean previous builds
Write-Host "Cleaning previous build outputs..." -ForegroundColor Yellow
if (Test-Path ".\Releases") {
    Remove-Item ".\Releases" -Recurse -Force
    Write-Host "Removed existing Releases directory" -ForegroundColor Cyan
}

# Clean old builds
Write-Host "Cleaning old builds..."
dotnet clean $csproj.FullName -c $configuration -f $frameworkWin --verbosity quiet

# Build the project (framework-dependent for Velopack)
Write-Host "Building Windows app (framework-dependent for Velopack)..."
dotnet publish $csproj.FullName `
    -f $frameworkWin `
    -c $configuration `
    -p:WindowsPackageType=None `
    --verbosity minimal

if ($LASTEXITCODE -ne 0) {
    Write-Error "Build failed with exit code $LASTEXITCODE"
}

# Find the built output directory
$publishPath = Join-Path $projectDir "bin\$configuration\$frameworkWin\win10-x64\publish"

if (-not (Test-Path $publishPath)) {
    Write-Error "Could not find publish directory at: $publishPath"
}

# Check if Velopack CLI is available
Write-Host "Checking Velopack CLI availability..." -ForegroundColor Cyan
try {
    $vpkVersion = & vpk --version 2>$null
    Write-Host "Using Velopack v$($vpkVersion -replace '.*(\d+\.\d+\.\d+).*', '$1')" -ForegroundColor Cyan
} catch {
    Write-Error "Velopack CLI (vpk) not found. Please install it with: dotnet tool update -g vpk"
    exit 1
}

# Use Velopack to create installer
Write-Host "Creating Velopack installer..." -ForegroundColor Yellow

# Pack the application
Write-Host "Running vpk pack command..." -ForegroundColor Cyan

# Capture vpk output for better error reporting
try {
    $vpkOutput = & vpk pack `
        --packId $appId `
        --packVersion "1.0.0" `
        --packDir $publishPath `
        --mainExe "$projectName.exe" `
        --packTitle "$appName" `
        --packAuthors "Voizy Development" 2>&1
    $exitCode = $LASTEXITCODE

    Write-Host "Velopack output:" -ForegroundColor Yellow
    $vpkOutput | ForEach-Object { Write-Host "  $_" -ForegroundColor Gray }

    if ($exitCode -ne 0) {
        Write-Error "Velopack packaging failed with exit code $exitCode!"
        exit 1
    }
} catch {
    Write-Error "Velopack packaging failed with exception: $($_.Exception.Message)"
    exit 1
}

# Find the created installer exe
$installerPattern = "*Setup*.exe"
$installerFile = Get-ChildItem ".\Releases" -Filter $installerPattern | Sort-Object LastWriteTime -Descending | Select-Object -First 1

if (-not $installerFile) {
    Write-Error "Could not find Velopack installer exe in: .\Releases"
}

# Installer is already available in Releases directory

Write-Host ""
Write-Host "✅ Velopack installer created successfully!"
Write-Host "Installer exe: $($installerFile.FullName)"
Write-Host ""
Write-Host "To install the app:"
Write-Host "1. Go to: .\Releases"
Write-Host "2. Double-click: $($installerFile.Name)"
Write-Host "3. Follow the installation wizard"
Write-Host ""
Write-Host "Features:"
Write-Host "• Installs to Program Files"
Write-Host "• Creates Start Menu shortcuts"
Write-Host "• Adds uninstall entry in Windows Settings"
Write-Host "• Auto-updates support (for future releases)"
Write-Host "• Works on any Windows 10/11 machine (requires .NET 9.0)"
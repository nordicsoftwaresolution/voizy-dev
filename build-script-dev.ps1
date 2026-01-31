$ErrorActionPreference = "Stop"






# Configuration
$configuration = "Release"
$frameworkWin = "net9.0-windows10.0.19041.0"
$appName = "Voizy-Dev"
$appId = "Voizy-Dev"
$exeName = "Voizy-Dev-Setup.exe"
$appVersion = 50
# App.xaml.cs
# csproj

# ============================================================================




# Timing infrastructure
$scriptStartTime = [System.Diagnostics.Stopwatch]::StartNew()
$stepTimings = @{}

function Start-StepTimer($stepName) {
    $stepTimings[$stepName] = [System.Diagnostics.Stopwatch]::StartNew()
    Write-Host "🔄 Starting: $stepName..." -ForegroundColor Cyan
}

function Stop-StepTimer($stepName) {
    if ($stepTimings.ContainsKey($stepName)) {
        $stepTimings[$stepName].Stop()
        $elapsed = $stepTimings[$stepName].Elapsed
        Write-Host "✅ Completed: $stepName in $($elapsed.TotalSeconds.ToString("F2"))s" -ForegroundColor Green
    }
}

# Get project directory and name (needed early for logging service update)
$projectDir = Split-Path $MyInvocation.MyCommand.Path

Start-StepTimer "Configuration & Version Update"

# Update logging service with app name
$loggingServicePath = Join-Path $projectDir "Services\VoizyGoServices\LoggingService.cs"
$loggingServiceContent = Get-Content $loggingServicePath -Raw
$loggingServiceContent = $loggingServiceContent -replace 'return "Voizy-Dev1";', "return `"$appName`";"
Set-Content $loggingServicePath $loggingServiceContent
Write-Host "Updated LoggingService.cs with app name: $appName" -ForegroundColor Green

# Get project directory and name (duplicate line for compatibility)
$projectDir = Split-Path $MyInvocation.MyCommand.Path
Set-Location $projectDir

# Bump version
$appVersion = $appVersion + 1
Write-Host "Bumping app version to: $appVersion" -ForegroundColor Green

# Update appVersion in this build script file itself
$scriptPath = $MyInvocation.MyCommand.Path
$scriptContent = Get-Content $scriptPath -Raw
$scriptContent = $scriptContent -replace '\$appVersion = \d+', "`$appVersion = $appVersion"
Set-Content $scriptPath $scriptContent
Write-Host "Updated appVersion in build script to: $appVersion" -ForegroundColor Green

# Update ApplicationVersion in csproj file
$csprojPath = Join-Path $projectDir "maui-blazor-template.csproj"
$csprojContent = Get-Content $csprojPath -Raw
$csprojContent = $csprojContent -replace '<ApplicationVersion>\d+</ApplicationVersion>', "<ApplicationVersion>$appVersion</ApplicationVersion>"
Set-Content $csprojPath $csprojContent
Write-Host "Updated ApplicationVersion in csproj to: $appVersion" -ForegroundColor Green

$csproj = Get-ChildItem -Path $projectDir -Filter *.csproj | Select-Object -First 1
if (-not $csproj) {
    Write-Error "No .csproj file found in $projectDir"
}

$projectName = [System.IO.Path]::GetFileNameWithoutExtension($csproj.Name)
$publishRoot = Join-Path $projectDir "publish"

Stop-StepTimer "Configuration & Version Update"

Write-Host "Building $projectName for Windows..."
Write-Host "Configuration: $configuration"
Write-Host "Framework: $frameworkWin"
Write-Host ""

# Create publish directory if it doesn't exist
if (-not (Test-Path $publishRoot)) {
    Write-Host "Creating publish directory: $publishRoot"
    New-Item -ItemType Directory -Path $publishRoot | Out-Null
}

Start-StepTimer "Download Previous Releases"

# Download previous release for delta generation (if available)
Write-Host "Checking for previous releases for delta updates..." -ForegroundColor Cyan
try {
    $downloadOutput = & vpk download `
        --url "https://github.com/nordicsoftwaresolution/voizy-dev/releases/latest/download/" `
        --outputDir ".\Releases" 2>&1

    if ($LASTEXITCODE -eq 0) {
        Write-Host "Downloaded previous release for delta generation" -ForegroundColor Green
    } else {
        Write-Host "No previous releases found (this is expected for first release)" -ForegroundColor Yellow
    }
} catch {
    Write-Host "Could not download previous release (this is normal for first release)" -ForegroundColor Yellow
}

Stop-StepTimer "Download Previous Releases"

Start-StepTimer "Clean Builds"

# Clean previous builds (but keep downloaded releases for delta generation)
Write-Host "Cleaning previous build outputs..." -ForegroundColor Yellow
# Only remove if Releases directory exists and has content
if (Test-Path ".\Releases") {
    # Keep any downloaded releases for delta generation, remove everything else
    Get-ChildItem ".\Releases" -File | Where-Object { $_.Name -notlike "*$appId*" } | Remove-Item -Force
    Write-Host "Cleaned build outputs while preserving releases for delta generation" -ForegroundColor Cyan
}

# Clean old builds
Write-Host "Cleaning old builds..."
dotnet clean $csproj.FullName -c $configuration -f $frameworkWin --verbosity quiet

Stop-StepTimer "Clean Builds"

Start-StepTimer "Build Project"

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

Stop-StepTimer "Build Project"

# Check if Velopack CLI is available
Write-Host "Checking Velopack CLI availability..." -ForegroundColor Cyan
try {
    $vpkVersion = & vpk --version 2>$null
    Write-Host "Using Velopack v$($vpkVersion -replace '.*(\d+\.\d+\.\d+).*', '$1')" -ForegroundColor Cyan
} catch {
    Write-Error "Velopack CLI (vpk) not found. Please install it with: dotnet tool update -g vpk"
    exit 1
}

Start-StepTimer "Create Velopack Installer"

# Use Velopack to create installer
Write-Host "Creating Velopack installer..." -ForegroundColor Yellow

# Pack the application
Write-Host "Running vpk pack command..." -ForegroundColor Cyan

# Capture vpk output for better error reporting
try {
    $vpkOutput = & vpk pack `
        --packId $appId `
        --packVersion "1.0.$appVersion" `
        --packDir $publishPath `
        --mainExe "$projectName.exe" `
        --packTitle "$appName" `
        --packAuthors "Voizy Development" `
        --delta BestSize 2>&1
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

Stop-StepTimer "Create Velopack Installer"

Start-StepTimer "Create GitHub Release"

# Create GitHub release
$tagName = "v1.0.$appVersion"
$releaseTitle = "Voizy Dev v1.0.$appVersion"
$repoName = "nordicsoftwaresolution/voizy-dev"

Write-Host "Creating GitHub release..." -ForegroundColor Yellow
Write-Host "Repository: $repoName" -ForegroundColor Cyan
Write-Host "Tag: $tagName" -ForegroundColor Cyan
Write-Host "Title: $releaseTitle" -ForegroundColor Cyan

try {
    # Create and push git tag
    Write-Host "Creating and pushing git tag..." -ForegroundColor Cyan
    & git tag $tagName 2>&1
    if ($LASTEXITCODE -ne 0) { throw "Failed to create git tag" }

    & git push voizy-dev $tagName 2>&1
    if ($LASTEXITCODE -ne 0) { throw "Failed to push git tag" }

    # Create GitHub release
    Write-Host "Creating GitHub release..." -ForegroundColor Cyan

    # Create release with files
    Write-Host "Uploading release files..." -ForegroundColor Cyan

    # Get all files in the Releases directory for upload
    $releaseFiles = Get-ChildItem ".\Releases" -File | ForEach-Object { $_.FullName }
    Write-Host "Files to upload:" -ForegroundColor Cyan
    $releaseFiles | ForEach-Object { Write-Host "  $_" -ForegroundColor Gray }

    $releaseOutput = & gh release create $tagName `
        --repo $repoName `
        --title "$releaseTitle" `
        $releaseFiles 2>&1

    if ($LASTEXITCODE -ne 0) {
        # Check if it's an authentication issue
        if ($releaseOutput -match "401" -or $releaseOutput -match "authentication" -or $releaseOutput -match "not logged in") {
            throw "GitHub CLI authentication required. Please run 'gh auth login' and try again."
        } else {
            throw "GitHub CLI release creation failed: $releaseOutput"
        }
    }

    Write-Host "✅ GitHub release created successfully!" -ForegroundColor Green
    Write-Host "Release URL: https://github.com/$repoName/releases/tag/$tagName" -ForegroundColor Green

} catch {
    Write-Host "❌ Failed to create GitHub release: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "You can manually create the release at: https://github.com/$repoName/releases/new" -ForegroundColor Yellow
    Write-Host "Make sure GitHub CLI is authenticated: gh auth login" -ForegroundColor Yellow
    # Don't exit with error - let the build continue even if release fails
    # exit 1
}

Stop-StepTimer "Create GitHub Release"

# Final timing summary
$scriptStartTime.Stop()
$totalTime = $scriptStartTime.Elapsed

Write-Host ""
Write-Host "📊 Build Script Timing Summary:" -ForegroundColor Magenta
Write-Host "========================================" -ForegroundColor Magenta
$stepTimings.GetEnumerator() | Sort-Object { $_.Value.Elapsed.TotalSeconds } -Descending | ForEach-Object {
    $stepName = $_.Key
    $elapsed = $_.Value.Elapsed
    Write-Host ("{0,-30} : {1,8:F2}s" -f $stepName, $elapsed.TotalSeconds) -ForegroundColor Cyan
}
Write-Host "========================================" -ForegroundColor Magenta
Write-Host ("Total execution time: {0:F2} seconds ({1:F2} minutes)" -f $totalTime.TotalSeconds, $totalTime.TotalMinutes) -ForegroundColor Green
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











































$ErrorActionPreference = "Stop"


# Configuration
$configuration = "Release"
$frameworkWin = "net9.0-windows10.0.19041.0"
$exeName = "Voizy-Setup.exe"
$appVersion = 14

$appName = "Voizy" #Velopack packId
$appTitleAppXamlCs = "Voizy"
$ApplicationTitleCsproj = "Voizy"
$DisplayNameCsproj = "Voizy"
$ApplicationIdCsproj = "Voizy"

$IdentityNamePackageAppXmanifest = "Voizy"
$DisplayNamePackageAppXmanifest = "Voizy"
$PublisherDisplayNamePackageAppXmanifest = "Voizy"
$DescriptionPackageAppXmanifest = "Voizy"

$TitleIndexHtml = "Voizy"

# GitHub Release Configuration
$githubRepoOwner = "nordicsoftwaresolution"
$githubRepoName = "voizy"
$githubRemoteName = "voizy"
$releaseDownloadUrl = "https://github.com/$githubRepoOwner/$githubRepoName/releases/latest/download/"
$releaseTagPrefix = "v1.0."
$releaseTitlePrefix = "Voizy v1.0."

$velopackAuthorName = "Voizy"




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

Start-StepTimer "Clean Old Release Packages"

# Clean old nupkg files that don't match current version
$releasesPath = Join-Path $projectDir "Releases"
$currentVersionPattern = "1.0.$appVersion"

Write-Host "Cleaning old nupkg files from Releases folder..." -ForegroundColor Cyan
Write-Host "Keeping files with version pattern: $currentVersionPattern" -ForegroundColor Gray

if (Test-Path $releasesPath) {
    $nupkgFiles = Get-ChildItem $releasesPath -Filter "*.nupkg" -File
    $filesToDelete = $nupkgFiles | Where-Object { $_.Name -notlike "*$currentVersionPattern*" }

    if ($filesToDelete) {
        Write-Host "Found $($filesToDelete.Count) old nupkg file(s) to delete:" -ForegroundColor Yellow
        $filesToDelete | ForEach-Object { Write-Host "  $($_.Name)" -ForegroundColor Gray }

        $filesToDelete | Remove-Item -Force
        Write-Host "✅ Deleted $($filesToDelete.Count) old nupkg file(s)" -ForegroundColor Green
    } else {
        Write-Host "No old nupkg files found to delete" -ForegroundColor Green
    }
} else {
    Write-Host "Releases folder does not exist yet - no cleanup needed" -ForegroundColor Gray
}

Stop-StepTimer "Clean Old Release Packages"

Start-StepTimer "Configuration & Version Update"

# Update Settings.cs with RecordingSaveMode
$settingsPath = Join-Path $projectDir "Services\Settings.cs"
$settingsContent = Get-Content $settingsPath -Raw
$settingsContent = $settingsContent -replace 'public string RecordingSaveMode \{ get; set; \} = "[^"]*";', 'public string RecordingSaveMode { get; set; } = "notsave";'
Set-Content $settingsPath $settingsContent
Write-Host "Updated Settings.cs with RecordingSaveMode: notsave" -ForegroundColor Green

# Update logging service with app name
$loggingServicePath = Join-Path $projectDir "Services\VoizyGoServices\LoggingService.cs"
$loggingServiceContent = Get-Content $loggingServicePath -Raw
$loggingServiceContent = $loggingServiceContent -replace 'return "[^"]*";', "return `"$appName`";"
Set-Content $loggingServicePath $loggingServiceContent
Write-Host "Updated LoggingService.cs with app name: $appName" -ForegroundColor Green

# Update App.xaml.cs with app title
$appXamlCsPath = Join-Path $projectDir "App.xaml.cs"
$appXamlCsContent = Get-Content $appXamlCsPath -Raw
$appXamlCsContent = $appXamlCsContent -replace 'public const string AppTitle = "[^"]*"', "public const string AppTitle = `"$appTitleAppXamlCs`""
Set-Content $appXamlCsPath $appXamlCsContent
Write-Host "Updated App.xaml.cs with app title: $appTitleAppXamlCs" -ForegroundColor Green

# Update csproj file with application properties
$csprojPath = Join-Path $projectDir "maui-blazor-template.csproj"
$csprojContent = Get-Content $csprojPath -Raw
$csprojContent = $csprojContent -replace '<ApplicationTitle>[^<]*</ApplicationTitle>', "<ApplicationTitle>$ApplicationTitleCsproj</ApplicationTitle>"
$csprojContent = $csprojContent -replace '<DisplayName>[^<]*</DisplayName>', "<DisplayName>$DisplayNameCsproj</DisplayName>"
$csprojContent = $csprojContent -replace '<ApplicationId>[^<]*</ApplicationId>', "<ApplicationId>$ApplicationIdCsproj</ApplicationId>"
Set-Content $csprojPath $csprojContent
Write-Host "Updated csproj with ApplicationTitle: $ApplicationTitleCsproj" -ForegroundColor Green
Write-Host "Updated csproj with DisplayName: $DisplayNameCsproj" -ForegroundColor Green
Write-Host "Updated csproj with ApplicationId: $ApplicationIdCsproj" -ForegroundColor Green

# Update UpdateService.cs with correct repo URLs
$updateServicePath = Join-Path $projectDir "Services\UpdateService.cs"
$updateServiceContent = Get-Content $updateServicePath -Raw
$updateServiceContent = $updateServiceContent -replace 'nordicsoftwaresolution/voizy-dev', "nordicsoftwaresolution/$githubRepoName"
Set-Content $updateServicePath $updateServiceContent
Write-Host "Updated UpdateService.cs with repo: $githubRepoName" -ForegroundColor Green

# Update Package.appxmanifest with application properties
$appxManifestPath = Join-Path $projectDir "Platforms\Windows\Package.appxmanifest"
$appxManifestContent = Get-Content $appxManifestPath -Raw
$appxManifestContent = $appxManifestContent -replace 'Name="[^"]*"', "Name=`"$IdentityNamePackageAppXmanifest`""
$appxManifestContent = $appxManifestContent -replace '<DisplayName>[^<]*</DisplayName>', "<DisplayName>$DisplayNamePackageAppXmanifest</DisplayName>"
$appxManifestContent = $appxManifestContent -replace '<PublisherDisplayName>[^<]*</PublisherDisplayName>', "<PublisherDisplayName>$PublisherDisplayNamePackageAppXmanifest</PublisherDisplayName>"
$appxManifestContent = $appxManifestContent -replace 'DisplayName="[^"]*"', "DisplayName=`"$DisplayNamePackageAppXmanifest`""
$appxManifestContent = $appxManifestContent -replace 'Description="[^"]*"', "Description=`"$DescriptionPackageAppXmanifest`""
Set-Content $appxManifestPath $appxManifestContent
Write-Host "Updated Package.appxmanifest with Identity Name: $IdentityNamePackageAppXmanifest" -ForegroundColor Green
Write-Host "Updated Package.appxmanifest with Display Name: $DisplayNamePackageAppXmanifest" -ForegroundColor Green
Write-Host "Updated Package.appxmanifest with Publisher Display Name: $PublisherDisplayNamePackageAppXmanifest" -ForegroundColor Green
Write-Host "Updated Package.appxmanifest with Description: $DescriptionPackageAppXmanifest" -ForegroundColor Green

# Update index.html with page title
$indexHtmlPath = Join-Path $projectDir "wwwroot\index.html"
$indexHtmlContent = Get-Content $indexHtmlPath -Raw
$indexHtmlContent = $indexHtmlContent -replace '<title>[^<]*</title>', "<title>$TitleIndexHtml</title>"
Set-Content $indexHtmlPath $indexHtmlContent
Write-Host "Updated index.html with title: $TitleIndexHtml" -ForegroundColor Green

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
        --url "$releaseDownloadUrl" `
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
    Get-ChildItem ".\Releases" -File | Where-Object { $_.Name -notlike "*$appName*" } | Remove-Item -Force
    Write-Host "Cleaned build outputs while preserving releases for delta generation" -ForegroundColor Cyan
}

# Clean old builds
Write-Host "Cleaning old builds..."
dotnet clean $csproj.FullName -c $configuration -f $frameworkWin --verbosity quiet

Stop-StepTimer "Clean Builds"

Start-StepTimer "Build Project"

# Build the project (self-contained for Velopack)
Write-Host "Building Windows app (self-contained for Velopack)..."
dotnet publish $csproj.FullName `
    -f $frameworkWin `
    -c $configuration `
    -p:WindowsPackageType=None `
    -p:SelfContained=true `
    -p:WindowsAppSDKSelfContained=true `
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
        --packId $appName `
        --packVersion "1.0.$appVersion" `
        --packDir $publishPath `
        --mainExe "$projectName.exe" `
        --packTitle "$appName" `
        --packAuthors "$velopackAuthorName" `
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
$tagName = "v1.0.0.$appVersion"
$releaseTitle = "Voizy v1.0.0.$appVersion"
$repoName = "$githubRepoOwner/$githubRepoName"

Write-Host "Creating GitHub release..." -ForegroundColor Yellow
Write-Host "Repository: $repoName" -ForegroundColor Cyan
Write-Host "Tag: $tagName" -ForegroundColor Cyan
Write-Host "Title: $releaseTitle" -ForegroundColor Cyan

try {
    # Create and push git tag
    Write-Host "Creating and pushing git tag..." -ForegroundColor Cyan
    & git tag $tagName 2>&1
    if ($LASTEXITCODE -ne 0) { throw "Failed to create git tag" }

    & git push $githubRemoteName $tagName 2>&1
    if ($LASTEXITCODE -ne 0) { throw "Failed to push git tag" }

    # Create GitHub release
    Write-Host "Creating GitHub release..." -ForegroundColor Cyan

    # Create release with files
    Write-Host "Uploading release files..." -ForegroundColor Cyan

    # Get all files in the Releases directory for upload
    # Upload all non-nupkg files + only current version nupkg files
    $allFiles = Get-ChildItem ".\Releases" -File
    $nonNupkgFiles = $allFiles | Where-Object { $_.Extension -ne '.nupkg' }
    $currentVersionNupkgFiles = $allFiles | Where-Object { $_.Extension -eq '.nupkg' -and $_.Name -like "*1.0.$appVersion*" }
    $releaseFiles = ($nonNupkgFiles + $currentVersionNupkgFiles) | ForEach-Object { $_.FullName }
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
Write-Host "• Works on any Windows 10/11 machine (no prerequisites required)"
































$ErrorActionPreference = "Stop"

# ============================================================================
# KONFIGURATION - Ändra dessa värden efter behov
# ============================================================================

# Build-inställningar111
$configuration = "Release"
$frameworkWin  = "net9.0-windows10.0.19041.0"

# Certifikat för signering, eget cert: 7EAE7553470BA6362AEC8FBB3EDD818D308DE89E
$certificateThumbprint = "7EAE7553470BA6362AEC8FBB3EDD818D308DE89E"
$certificatePassword   = "1234"

# Toggle för kodsignering (sätt till $false för att skippa signering)
$enableCodeSigning = $true

# AppX bundle signing toggle (keeps MSIX bundle signing in sync)
$appxBundleSigningEnabled = if ($enableCodeSigning) { "true" } else { "false" }

# MSIX-paketnamn (filnamn, inte package identity)
$msixName = "Voizy-Go-Test"

# GitHub-inställningar för release och auto-uppdatering

$uploadToGitHub = $true
$githubUser = "VilhelmCarlReinhold"
$githubRepo = "voizy-go-public-test"

# Publisher i Package.appxmanifest (måste matcha certifikatets CN)
$publisherName = "CN=Voizy Development CA"

# Release-inställningar
$releaseTitle = "Voizy Go Public Test"
$releaseNotes = "Voizy Go Public Test"

# Version - denna bumpas automatiskt av scriptet
$applicationVersion = 66

# ApplicationId i csproj - uppdateras i csproj vid build
$applicationId = "com.voizy.go.public.test"

# App-namn - uppdateras i csproj vid build
$applicationTitle = "Voizy Go Test"
$displayName = "Voizy Go Test"

# DisplayName i Package.appxmanifest - uppdateras vid build
$manifestPropertiesDisplayName = "Voizy Go Test"      # Properties > DisplayName
$manifestVisualElementsDisplayName = "Voizy Go Test"  # Application > VisualElements > DisplayName

# ============================================================================
# SCRIPT START - Ändra normalt inte nedan
# ============================================================================

# Projektmapp = där scriptet ligger
$projectDir = Split-Path $MyInvocation.MyCommand.Path
Set-Location $projectDir

# Hämta projektnamn från .csproj
$csproj = Get-ChildItem -Path $projectDir -Filter *.csproj | Select-Object -First 1
if (-not $csproj) {
    Write-Error "Hittar ingen .csproj i $projectDir"
}

$projectName = [System.IO.Path]::GetFileNameWithoutExtension($csproj.Name)
$publishRoot = Join-Path $projectDir "publish"

Write-Host "Projekt: $projectName"
Write-Host "Configuration: $configuration"
Write-Host "Framework (Windows): $frameworkWin"
Write-Host ""

# Rensa/skapa publish-mapp
if (-not (Test-Path $publishRoot)) {
    Write-Host "Skapar publish-mapp: $publishRoot"
    New-Item -ItemType Directory -Path $publishRoot | Out-Null
} else {
    Write-Host "Rensar befintlig publish-mapp: $publishRoot"
    Get-ChildItem $publishRoot | Remove-Item -Force -Recurse
}
Write-Host ""

# === STEG 1: Bumpa ApplicationVersion automatiskt ===
Write-Host "=== Bumpar version ==="

# Hämta ApplicationDisplayVersion från csproj
[xml]$csprojXml = Get-Content $csproj.FullName
$displayVersion = $csprojXml.Project.PropertyGroup.ApplicationDisplayVersion | Where-Object { $_ }
if (-not $displayVersion) {
    Write-Error "Hittar inte ApplicationDisplayVersion i $($csproj.FullName). Lägg till <ApplicationDisplayVersion>1.0.0</ApplicationDisplayVersion> i PropertyGroup."
}

# Bumpa applicationVersion (från config-sektionen ovan)
$currentAppVersion = $applicationVersion
$newAppVersion = $applicationVersion + 1

# Uppdatera detta script med ny applicationVersion
$scriptPath = $MyInvocation.MyCommand.Path
$scriptContent = Get-Content $scriptPath -Raw
$scriptContent = $scriptContent -replace '\$applicationVersion = \d+', "`$applicationVersion = $newAppVersion"
$scriptContent | Set-Content $scriptPath -NoNewline

# Uppdatera csproj med ny ApplicationVersion, ApplicationId, ApplicationTitle och DisplayName
$csprojContent = Get-Content $csproj.FullName -Raw
$csprojContent = $csprojContent -replace '<ApplicationVersion>\d+</ApplicationVersion>', "<ApplicationVersion>$newAppVersion</ApplicationVersion>"
$csprojContent = $csprojContent -replace '<ApplicationId>[^<]+</ApplicationId>', "<ApplicationId>$applicationId</ApplicationId>"
$csprojContent = $csprojContent -replace '<ApplicationTitle>[^<]+</ApplicationTitle>', "<ApplicationTitle>$applicationTitle</ApplicationTitle>"
$csprojContent = $csprojContent -replace '<DisplayName>[^<]+</DisplayName>', "<DisplayName>$displayName</DisplayName>"
$csprojContent | Set-Content $csproj.FullName -NoNewline

# Uppdatera Package.appxmanifest med DisplayName-värden
$manifestPath = Join-Path $projectDir "Platforms\Windows\Package.appxmanifest"
if (Test-Path $manifestPath) {
    $manifestContent = Get-Content $manifestPath -Raw
    # Properties > DisplayName (mellan <Properties> och </Properties>)
    $manifestContent = $manifestContent -replace '(<Properties>[\s\S]*?<DisplayName>)[^<]+(</DisplayName>)', "`$1$manifestPropertiesDisplayName`$2"
    # VisualElements DisplayName attribute
    $manifestContent = $manifestContent -replace '(<uap:VisualElements[\s\S]*?DisplayName=")[^"]+(")', "`$1$manifestVisualElementsDisplayName`$2"
    $manifestContent | Set-Content $manifestPath -NoNewline
    Write-Host "Package.appxmanifest uppdaterad med DisplayName-värden"
}

# Beräkna fullständig version (används för .appinstaller och release tag)
$fullVersion = "$displayVersion.$newAppVersion"

Write-Host "ApplicationDisplayVersion: $displayVersion (oförändrad)"
Write-Host "ApplicationVersion bumpas: $currentAppVersion -> $newAppVersion"
Write-Host "MSIX-version blir: $fullVersion"
Write-Host ""

# === STEG 1.5: Rensa gamla byggen för att undvika cache-problem ===
Write-Host "=== Rensar gamla byggen ==="
dotnet clean $csproj.FullName -c $configuration -f $frameworkWin --verbosity quiet
$appPackagesPath = Join-Path $projectDir "bin\$configuration\$frameworkWin\win10-x64\AppPackages"
if (Test-Path $appPackagesPath) {
    Write-Host "Tar bort gamla AppPackages: $appPackagesPath"
    Remove-Item -Recurse -Force $appPackagesPath
}
Write-Host ""

# === STEG 2: Bygger Windows MSIX ===
if ($enableCodeSigning) {
    Write-Host "=== Steg 2: Bygger Windows MSIX (signerad med certifikat) ==="
    dotnet publish `
        $csproj.FullName `
        -f $frameworkWin `
        -c $configuration `
        -p:WindowsPackageType=MSIX `
        -p:AppxPackageSigningEnabled=true `
        -p:PackageCertificateThumbprint=$certificateThumbprint `
        -p:PackageCertificatePassword=$certificatePassword
} else {
    Write-Host "=== Steg 2: Bygger Windows MSIX (UTAN signering) ==="
    dotnet publish `
        $csproj.FullName `
        -f $frameworkWin `
        -c $configuration `
        -p:WindowsPackageType=MSIX `
        -p:AppxPackageSigningEnabled=false
}

    $appPackagesPath = Join-Path $projectDir "bin\$configuration\$frameworkWin\win10-x64\AppPackages"
    if (-not (Test-Path $appPackagesPath)) {
        Write-Error "Hittar inte AppPackages-mapp: $appPackagesPath"
    }

    $msixFile = Get-ChildItem $appPackagesPath -Recurse -Filter *.msix | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $msixFile) {
        Write-Error "Hittar ingen .msix i $appPackagesPath (kolla build-loggen för fel)"
    }

    # Create MSIX bundle manually using MakeAppx.exe
    Write-Host "Skapar MSIX bundle från MSIX paket..."
    $msixDir = Split-Path $msixFile.FullName -Parent
    $bundlePath = Join-Path $msixDir "$msixName.msixbundle"

    # Use MakeAppx.exe to create bundle (requires Windows SDK)
    $makeAppxPath = "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.0.19041.0\x64\MakeAppx.exe"
    if (Test-Path $makeAppxPath) {
        $bundleArgs = "bundle", "/d", $msixDir, "/p", $bundlePath
        & $makeAppxPath $bundleArgs
        if ($LASTEXITCODE -eq 0) {
            Write-Host "MSIX bundle skapad framgångsrikt!"
        } else {
            Write-Host "MakeAppx.exe misslyckades, använder MSIX istället"
            $bundlePath = $msixFile.FullName  # Fall back to MSIX
        }
    } else {
        Write-Host "MakeAppx.exe hittades inte, använder MSIX istället"
        $bundlePath = $msixFile.FullName  # Fall back to MSIX
    }

    $destBundle = Join-Path $publishRoot "$msixName.msixbundle"
    Copy-Item $bundlePath $destBundle -Force

    if ($enableCodeSigning) {
        Write-Host "MSIX/MSIX bundle klar och signerad!"
    } else {
        Write-Host "MSIX/MSIX bundle klar (ej signerad - kräver Developer Mode för installation)!"
    }
    Write-Host "  Källa: $bundlePath"
    Write-Host "  Kopierad till: $destBundle"
Write-Host ""

# === STEG 3: Skapa .appinstaller fil för auto-uppdatering ===
Write-Host "=== Steg 3: Skapar .appinstaller fil ==="

# ApplicationId kommer från config-sektionen ($applicationId)

# Determine package type and URI
$packageFileName = if ($bundlePath.EndsWith('.msixbundle')) { "$msixName.msixbundle" } else { "$msixName.msix" }
$packageUri = "https://github.com/$githubUser/$githubRepo/releases/latest/download/$packageFileName"
$appInstallerUri = "https://github.com/$githubUser/$githubRepo/releases/latest/download/$msixName.appinstaller"

$appInstallerContent = @"
<?xml version="1.0" encoding="utf-8"?>
<AppInstaller
  Uri="$appInstallerUri"
  Version="$fullVersion"
  xmlns="http://schemas.microsoft.com/appx/appinstaller/2018">

  <MainPackage
    Name="$applicationId"
    Publisher="$publisherName"
    Version="$fullVersion"
    Uri="$packageUri"
    ProcessorArchitecture="x64" />

  <UpdateSettings>
    <OnLaunch HoursBetweenUpdateChecks="168" UpdateBlocksActivation="true" />
    <AutomaticBackgroundTask />
    <ForceUpdateFromAnyVersion>true</ForceUpdateFromAnyVersion>
  </UpdateSettings>

</AppInstaller>
"@

$destAppInstaller = Join-Path $publishRoot "$msixName.appinstaller"
$appInstallerContent | Out-File -FilePath $destAppInstaller -Encoding UTF8

Write-Host "AppInstaller skapad: $destAppInstaller"
Write-Host "  Version: $fullVersion"
Write-Host "  Update URL: https://github.com/$githubUser/$githubRepo/releases/latest/download/"
Write-Host ""

# === STEG 4: Ladda upp till GitHub Release (bara om uploadToGitHub är true) ===
if ($uploadToGitHub) {
    Write-Host "=== Steg 4: Skapar GitHub Release ==="

    $releaseTag = $fullVersion

    Write-Host "  Tag: $releaseTag"
    Write-Host "  Title: $releaseTitle"
    Write-Host ""

    # Kontrollera att gh CLI är installerat
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) {
        Write-Error "GitHub CLI (gh) är inte installerat. Installera från https://cli.github.com/"
    }

    # Kontrollera att användaren är inloggad
    $ghAuthStatus = gh auth status 2>&1
    if ($LASTEXITCODE -ne 0) {
        Write-Error "Du är inte inloggad i GitHub CLI. Kör 'gh auth login' först."
    }

    # Ta bort eventuell befintlig release med samma tag
    Write-Host "Tar bort eventuell befintlig release med tag $releaseTag..."
    gh release delete $releaseTag --repo "$githubUser/$githubRepo" --yes 2>$null
    # Ta även bort taggen om den finns
    gh api --method DELETE "repos/$githubUser/$githubRepo/git/refs/tags/$releaseTag" 2>$null

    # Skapa ny release och ladda upp filer
    Write-Host "Skapar ny release och laddar upp filer..."
    gh release create $releaseTag `
        --repo "$githubUser/$githubRepo" `
        --title "$releaseTitle" `
        --notes "$releaseNotes" `
        "$destBundle" `
        "$destAppInstaller"

    if ($LASTEXITCODE -eq 0) {
        Write-Host ""
        Write-Host "✅ Release skapad!"
        Write-Host "  URL: https://github.com/$githubUser/$githubRepo/releases/tag/$releaseTag"
    } else {
        Write-Error "Kunde inte skapa GitHub release"
    }
} else {
    Write-Host "=== Steg 4: Hoppar över GitHub Release (uploadToGitHub = $false) ==="
    Write-Host "Filer sparade lokalt i publish-mappen"
}

Write-Host ""
Write-Host "✅ Bygg klar!"
Write-Host "Färdiga filer ligger i:"
Write-Host "  $publishRoot"
Get-ChildItem $publishRoot | Format-Table Name, Length, LastWriteTime

Write-Host ""
if ($uploadToGitHub) {
    Write-Host "Användare kan nu installera via:"
    Write-Host "  https://github.com/$githubUser/$githubRepo/releases/latest/download/$msixName.appinstaller"
} else {
    Write-Host "För lokal användning:"
    if ($bundlePath.EndsWith('.msixbundle')) {
        Write-Host "  MSIX bundle: $destBundle"
    } else {
        Write-Host "  MSIX-fil: $destBundle"
    }
    Write-Host "  AppInstaller-fil: $destAppInstaller"
}
Write-Host ""
Write-Host "För lokal test:"
Write-Host "1. Dubbelklicka på voizy-dev.cer och installera till 'Trusted Root Certification Authorities'"
if ($bundlePath.EndsWith('.msixbundle')) {
    Write-Host "2. Dubbelklicka på $destBundle för att installera appen"
} else {
    Write-Host "2. Dubbelklicka på $destBundle för att installera appen"
}
